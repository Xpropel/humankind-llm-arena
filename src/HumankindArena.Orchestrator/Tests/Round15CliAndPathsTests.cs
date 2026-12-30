using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 15 Track B behavioral &amp; contract tests:
///  - R15B-1: Native Bridge EffectLines gating (Tenets, Ideology Sections, Wonders, Resources, Narrative TargetScope, EndGame RequiredTechnologies) with archived fallbacks preserved.
///  - R15B-2: TechnologyCompleteState.EraUnlockStates compact rendering in ResearchTreePanel &amp; RenderResearchPanel.
///  - R15B-3: FieldOperationsPanel deduplicated native tag handling &amp; broadened combat-relevant tags without fabricated capabilities.
///  - R15B-4: Path parameterization via HUMANKIND_INSTALL_DIR / HUMANKIND_GAME_DIR / HK_ARENA_RUNS_DIR / HK_ARENA_REPLAYS_DIR with graceful local fallbacks.
///  - R15B-5: Strict &lt;= 970 line caps and zero forbidden symbols across all modified Track B files.
/// </summary>
internal static class Round15CliAndPathsTests
{
    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Path.GetDirectoryName(typeof(Round15CliAndPathsTests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static string StripCSharpComments(string source)
    {
        string noBlock = Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        return Regex.Replace(noBlock, @"//[^\r\n]*", string.Empty);
    }

    private static EmpireCompleteHumanView BuildBaseView(string bridgeVersion = "0.6.20") => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = bridgeVersion,
            GameId = "r15b-game",
            LoadId = "r15b-load",
            SandboxFrame = 1200,
            Turn = 42,
            WorldWidth = 20,
            WorldHeight = 12,
            WorldWrap = true,
            EmpireIndex = 0,
            EmpireName = "Babylonians",
            NumberOfMajorEmpires = 4,
            IsAlive = true,
            OwnFame = 850f,
            OwnFameExact = 850m,
            FameLeaderboardEnabled = true,
            OwnFameRank = 1,
            KnownFameStandings = new()
            {
                new() { EmpireIndex = 0, IsSelf = true, IsAlive = true },
                new() { EmpireIndex = 1, IsAlive = true }
            }
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 2,
            CurrentFactionName = "Civilization_Era2_Carthage",
            CurrentFactionLocalizedName = "Carthaginians",
            EraStarsEarned = 3,
            EraStarsRequired = 7
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 500f,
            MoneyStockExact = 500m,
            MoneyNet = 40f,
            MoneyNetExact = 40m,
            InfluenceStock = 600f,
            InfluenceStockExact = 600m,
            InfluenceNet = 25f,
            InfluenceNetExact = 25m,
            ResearchNet = 60f,
            ResearchNetExact = 60m,
            CityCap = 3,
            CityCountingTowardCap = 1
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 1001UL,
                Name = "Carthage",
                Status = "City",
                IsCapital = true,
                IsAbleToProduce = true,
                Column = 5,
                Row = 5,
                TileIndex = 105,
                MainTerritoryIndex = 1,
                AttachedTerritoryIndices = new List<int> { 1 },
                Population = 8,
                PopulationLimit = 12,
                Yields = new FimsDto { Food = 30f, Industry = 28f, Money = 22f, Science = 20f }
            }
        }
    };

    public static void Register(Action<string, Action> Run, Action<bool, string> Assert)
    {
        Run("R15B-1: Native Bridge EffectLines (Tenets, Ideology, Wonders, Resources), Narrative TargetScope & EndGame RequiredTechnologies render cleanly without disk scraping while archival fallbacks survive", () =>
        {
            var view = BuildBaseView("0.6.20");

            // (a) Tenets: TenetsEffectsPopulatedByBridge=true renders EffectLines directly and skips disk fallback for empty tenets.
            view.Religion.StateReligionIndex = 0;
            view.Religion.StateReligionName = "Solarism";
            view.Religion.TenetsEffectsPopulatedByBridge = true;
            view.Religion.KnownReligions.Add(new ReligionSummaryDto
            {
                ReligionIndex = 0,
                Name = "Solarism",
                LeaderEmpireIndex = 0,
                FollowersCount = 12,
                HolySitesCount = 1,
                Tier = 0,
                AdoptedTenetNames = new List<string> { "ReligionTenet_Tier0_Tenet01" }
            });
            view.Religion.Tenets = new List<TenetDto>
            {
                new()
                {
                    DefinitionName = "ReligionTenet_Tier0_Tenet01",
                    LocalizedName = "Polytheism",
                    TierIndex = 0,
                    OwnerReligionIndex = 0,
                    IsAvailable = false,
                    EffectLines = new List<string> { "+2 Faith per District (native bridge line)" }
                },
                new()
                {
                    DefinitionName = "ReligionTenet_Tier0_Tenet02",
                    LocalizedName = "Shamanism",
                    TierIndex = 0,
                    IsAvailable = true,
                    EffectLines = new List<string>() // intentionally empty under TenetsEffectsPopulatedByBridge=true
                }
            };
            string relPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(relPanel.Contains("+2 Faith per District (native bridge line)", StringComparison.Ordinal),
                $"Religion panel must render native Tenet.EffectLines.\nPanel:\n{relPanel}");
            string? skippedEmpty = EnginePanelInspector.ResolveTenetEffectDescription(view.Religion.Tenets[1], populatedByBridge: true);
            Assert(skippedEmpty == null,
                $"TenetsEffectsPopulatedByBridge=true must skip disk AssetBundle lookup for empty EffectLines, got '{skippedEmpty}'.");

            // Legacy archived tenet (TenetsEffectsPopulatedByBridge=null, EffectLines empty) falls back cleanly.
            var legacyRel = BuildBaseView("0.6.16");
            legacyRel.Religion.TenetsEffectsPopulatedByBridge = null;
            legacyRel.Religion.Tenets = new List<TenetDto>
            {
                new() { DefinitionName = "ReligionTenet_Tier0_Tenet01", LocalizedName = "Polytheism", TierIndex = 0, IsAvailable = true }
            };
            string legacyRelPanel = EnginePanelInspector.InspectPanel(legacyRel, "religion", null);
            Assert(legacyRelPanel.Contains("Polytheism", StringComparison.Ordinal),
                $"Legacy archived religion view must still render cleanly.\nPanel:\n{legacyRelPanel}");

            // (b) Ideology Sections: EffectLines preferred over PublicDescriptors / disk lookup.
            view.CultureAndCivics.AxesUnlocked = true;
            view.CultureAndCivics.CombinationUnlocked = true;
            view.CultureAndCivics.ActiveCombination = "Balanced";
            view.CultureAndCivics.IdeologicalAxes = new List<IdeologicalAxisDto>
            {
                new()
                {
                    AxisName = "IdeologicalAxis_Order",
                    LocalizedAxisName = "Order",
                    OrientationName = "Authority",
                    Value = 4,
                    SectionIndex = 0,
                    IsActive = true,
                    Sections = new List<IdeologySectionDto>
                    {
                        new()
                        {
                            Orientation = "Authority",
                            SectionIndex = 0,
                            Minimum = 3,
                            Maximum = 6,
                            PublicDescriptors = new List<string> { "Effect_Fake_Descriptor_Should_Not_Be_Used" },
                            EffectLines = new List<string> { "+10 Stability on all Cities (native ideology)" }
                        }
                    }
                }
            };
            string ideoSummary = LiveSocietyReadout.Summary(view.CultureAndCivics, detailed: false);
            Assert(ideoSummary.Contains("ActiveBonus=+10 Stability on all Cities (native ideology)", StringComparison.Ordinal) &&
                   !ideoSummary.Contains("Effect_Fake_Descriptor_Should_Not_Be_Used", StringComparison.Ordinal),
                $"LiveSocietyReadout must prefer IdeologySectionDto.EffectLines.\nSummary:\n{ideoSummary}");

            // Legacy ideology section without EffectLines preserves PublicDescriptors fallback.
            var legacyCc = new CultureAndCivicsState
            {
                AxesUnlocked = true,
                IdeologicalAxes = new List<IdeologicalAxisDto>
                {
                    new()
                    {
                        AxisName = "IdeologicalAxis_Order",
                        LocalizedAxisName = "Order",
                        OrientationName = "Authority",
                        Value = 4,
                        SectionIndex = 0,
                        IsActive = true,
                        Sections = new List<IdeologySectionDto>
                        {
                            new()
                            {
                                Orientation = "Authority",
                                SectionIndex = 0,
                                Minimum = 3,
                                Maximum = 6,
                                PublicDescriptors = new List<string> { "Effect_Legacy_Fallback_Tag" }
                            }
                        }
                    }
                }
            };
            string legacyIdeo = LiveSocietyReadout.Summary(legacyCc, detailed: false);
            Assert(legacyIdeo.Contains("ActiveBonus=Effect_Legacy_Fallback_Tag", StringComparison.Ordinal),
                $"Legacy IdeologySectionDto with empty EffectLines must keep PublicDescriptors fallback.\nSummary:\n{legacyIdeo}");

            // (c) Artificial Wonders: native EffectLines used; hidden/masked wonder suppressed without disk scraping.
            view.WondersAndProjects.ArtificialWonders = new List<ArtificialWonderDto>
            {
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era1_PyramidsOfGiza",
                    LocalizedName = "Pyramids of Giza",
                    EraIndex = 1,
                    Status = "Unclaimed",
                    ClaimCheckKnown = true,
                    CanClaimNow = true,
                    EffectLines = new List<string> { "-25% District Industry Cost (native wonder)" }
                },
                new()
                {
                    DefinitionName = "Extension_ArtificialWonder_Era2_Colossus",
                    LocalizedName = "Colossus",
                    EraIndex = 2,
                    Status = "Hidden",
                    ClaimCheckKnown = false,
                    EffectLines = new List<string>()
                }
            };
            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wondersPanel.Contains("-25% District Industry Cost (native wonder)", StringComparison.Ordinal),
                $"Wonders panel must render native ArtificialWonderDto.EffectLines.\nPanel:\n{wondersPanel}");
            Assert(EnginePanelInspector.IsWonderHiddenOrMasked(view.WondersAndProjects.ArtificialWonders[1]) &&
                   EnginePanelInspector.ResolveWonderEffectDescription(view.WondersAndProjects.ArtificialWonders[1], 400) == null,
                "Hidden/masked wonder must never scrape AssetBundles.");

            // (d) Resources: native EffectLines and WondrousEffectLines render in Economy, ResourceDetail, and Trade.
            view.Economy.Resources = new List<EmpireResourceStateDto>
            {
                new()
                {
                    Name = "Luxury11",
                    LocalizedName = "Salt",
                    MapResourceName = "Resource11",
                    IsStrategic = false,
                    HasAppeared = true,
                    IsDiscovered = true,
                    HaveGodAccess = false,
                    TotalAccessCount = 2,
                    DepositsInOwnTerritories = 1,
                    ExtractedInOwnTerritories = 1,
                    ProducedAccessCount = 1m,
                    WondrousDefinitionName = "Extension_Wondrous_Resource11",
                    IsWondrous = true,
                    WondrousOwnerEmpireIndex = 0,
                    EffectLines = new List<string> { "+4 Stability, +2 Food on Cities (native luxury)" },
                    WondrousEffectLines = new List<string> { "+15% Food on Empire (native manufactory)" }
                }
            };
            string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPanel.Contains("+4 Stability, +2 Food on Cities (native luxury)", StringComparison.Ordinal) &&
                   econPanel.Contains("+15% Food on Empire (native manufactory)", StringComparison.Ordinal),
                $"Economy panel must render native Resource EffectLines & WondrousEffectLines.\nPanel:\n{econPanel}");
            Assert(EnginePanelInspector.TryInspectResource(view, "resource:Luxury11", out string resDetail) &&
                   resDetail.Contains("Effects=+4 Stability, +2 Food on Cities (native luxury)", StringComparison.Ordinal) &&
                   resDetail.Contains("ManufactoryEffects=+15% Food on Empire (native manufactory)", StringComparison.Ordinal),
                $"ResourceDetail must surface native EffectLines & WondrousEffectLines.\nDetail:\n{resDetail}");

            // (e) Narrative Status TargetScope surfaced in live NarrativeEffects & preserved without duplicate disk lookup in legacy ExpandNarrativeEffectToken.
            var statusChoice = new NarrativeChoiceDto
            {
                ChoiceIndex = 0,
                Title = "Fortify Frontier",
                IsAvailable = true,
                FailureFlags = "None",
                Effects = new List<NarrativeEffectDto>
                {
                    new()
                    {
                        Kind = "SimulationEventEffect_ApplyStatus",
                        DefinitionNames = new List<string> { "Status_City_BorderWatch" },
                        DurationIsPermanent = false,
                        EffectiveDurationTurns = 10,
                        TargetScope = "AllMatchingCities",
                        LocalizedDescription = "+5 Combat Strength on Garrison"
                    }
                }
            };
            var liveLines = NarrativeEffects.Lines(statusChoice, live: true);
            Assert(liveLines.Count == 1 &&
                   liveLines[0].Contains("[duration=10 turns]", StringComparison.Ordinal) &&
                   liveLines[0].Contains("[Scope: AllMatchingCities]", StringComparison.Ordinal),
                $"NarrativeEffects must surface NarrativeEffectDto.TargetScope. Got: {string.Join(" | ", liveLines)}");
            string expandedLegacy = MandatoryDecisionService.ExpandNarrativeEffectToken(liveLines[0], "NarrativeEvent_Unknown_Test");
            Assert(expandedLegacy.Contains("[Scope: AllMatchingCities]", StringComparison.Ordinal),
                $"ExpandNarrativeEffectToken must preserve native [Scope: ...] without overwriting/duplicating. Got: {expandedLegacy}");

            // (f) EndGame RequiredTechnologies rendered cleanly in EndGameStatus & CurrentRulesPanel.
            view.Meta.EndGame = new EndGameStatusDto
            {
                DefinitionName = "EndGameDefinition_Default",
                EndGameStatus = "NotEnded",
                Conditions = new List<EndGameConditionDto>
                {
                    new()
                    {
                        DefinitionName = "EndGameCondition_ResearchesDone",
                        TypeName = "ResearchesDone",
                        IsEnabled = true,
                        IsHidden = false,
                        RequiredTechnologies = new List<string> { "Technology_Era6_Fusion", "Technology_Era6_Exoplanet" }
                    }
                }
            };
            string endGameBlock = EnginePanelInspector.FormatEndGameStatusLine(view);
            Assert(endGameBlock.Contains("RequiredTechnologies=[Technology_Era6_Fusion, Technology_Era6_Exoplanet]", StringComparison.Ordinal),
                $"FormatEndGameStatusLine must render EndGameConditionDto.RequiredTechnologies.\nBlock:\n{endGameBlock}");
            string rulesSummary = CurrentRulesPanel.Format(view);
            Assert(rulesSummary.Contains("End-game required technologies (ResearchesDone): Technology_Era6_Fusion, Technology_Era6_Exoplanet", StringComparison.Ordinal),
                $"CurrentRulesPanel must render EndGameConditionDto.RequiredTechnologies.\nRules:\n{rulesSummary}");
        });

        Run("R15B-2: ResearchTreePanel and RenderResearchPanel render TechnologyCompleteState.EraUnlockStates cleanly and omit cleanly when empty", () =>
        {
            var view = BuildBaseView("0.6.20");
            view.Technology.AllTechnologies = new List<TechnologyNodeDto>
            {
                new() { DefinitionName = "Technology_Era1_Calendar", LocalizedName = "Calendar", EraIndex = 1, State = "Completed", Cost = 100f },
                new() { DefinitionName = "Technology_Era2_Conquest", LocalizedName = "Conquest", EraIndex = 2, State = "Available", Cost = 200f }
            };
            view.Technology.CompletedCount = 1;
            view.Technology.AvailableCount = 1;

            // Empty/legacy EraUnlockStates -> zero noise.
            Assert(EnginePanelInspector.FormatTechnologyEraUnlockStatesLine(view.Technology) == string.Empty,
                "Empty EraUnlockStates must return empty string.");
            string overviewEmpty = EnginePanelInspector.InspectPanel(view, "research", null);
            string treeEmpty = EnginePanelInspector.InspectPanel(view, "research", "era:2");
            Assert(!overviewEmpty.Contains("Era Unlock States", StringComparison.Ordinal) &&
                   !treeEmpty.Contains("Era Unlock States", StringComparison.Ordinal),
                "Research panels must omit Era Unlock States cleanly when empty.");

            // Populated EraUnlockStates -> concise 1-line summary in both overview and filtered ResearchTreePanel.
            view.Technology.EraUnlockStates = new List<TechnologyEraStateDto>
            {
                new() { EraIndex = 2, EraDefinitionName = "Era2", LocalizedName = "Classical Era", State = "Unlocked" },
                new() { EraIndex = 0, EraDefinitionName = "Era0", LocalizedName = string.Empty, State = "Unlocked" },
                new() { EraIndex = 3, EraDefinitionName = "Era3", LocalizedName = "Medieval Era", State = "Locked" },
                new() { EraIndex = 1, EraDefinitionName = "Era1", LocalizedName = "Ancient Era", State = "Unlocked" }
            };
            string formatted = EnginePanelInspector.FormatTechnologyEraUnlockStatesLine(view.Technology);
            Assert(formatted == "- **Era Unlock States**: Era 0: Unlocked | Era 1 (Ancient Era): Unlocked | Era 2 (Classical Era): Unlocked | Era 3 (Medieval Era): Locked",
                $"Unexpected EraUnlockStates formatting: '{formatted}'");

            string overviewPopulated = EnginePanelInspector.InspectPanel(view, "research", null);
            string treePopulated = EnginePanelInspector.InspectPanel(view, "research", "era:2");
            Assert(overviewPopulated.Contains(formatted, StringComparison.Ordinal) &&
                   treePopulated.Contains(formatted, StringComparison.Ordinal),
                $"Both research overview and ResearchTreePanel must render EraUnlockStates.\nOverview:\n{overviewPopulated}\nTree:\n{treePopulated}");
        });

        Run("R15B-3: FieldOperationsPanel renders broadened combat ability tags accurately from native tags with zero fabricated capabilities", () =>
        {
            var view = BuildBaseView("0.6.20");
            var bombardUnit = new UnitCompleteState
            {
                UnitGuid = 5001UL,
                DefinitionName = "Unit_Era3_Trebuchet",
                AttackRange = 4f,
                HealthRatio = 1f,
                MovementRatio = 1f,
                OwnAbilityTags = new List<string> { "Artillery", "CannotRetaliate", "CannotRetreat", "Immobile" },
                Operations = new UnitOperationsDto { BombardPerTurn = 1f }
            };
            var navalUnit = new UnitCompleteState
            {
                UnitGuid = 5002UL,
                DefinitionName = "Unit_Era2_Bireme",
                AttackRange = 1f,
                HealthRatio = 1f,
                MovementRatio = 1f,
                OwnAbilityTags = new List<string> { "Seafaring", "CoastalVessel", "ZoneOfControlInescapable", "Fervor", "Light", "CannotAttack" }
            };
            var plainUnit = new UnitCompleteState
            {
                UnitGuid = 5003UL,
                DefinitionName = "Unit_Era2_Swordsmen",
                AttackRange = 1f,
                HealthRatio = 1f,
                MovementRatio = 1f,
                OwnAbilityTags = new List<string>() // explicitly empty per-unit tags
            };
            var legacyNullTagsUnit = new UnitCompleteState
            {
                UnitGuid = 5004UL,
                DefinitionName = "Unit_Legacy_Galley",
                AttackRange = 1f,
                HealthRatio = 1f,
                MovementRatio = 1f,
                OwnAbilityTags = null // absent per-unit tags; may derive ONLY :EveryUnit from AvailableUnitTags
            };

            string opsText = EnginePanelInspector.UnitOperations(bombardUnit);
            Assert(opsText.Contains("artillery_strike", StringComparison.Ordinal) &&
                   opsText.Contains("CannotRetaliate", StringComparison.Ordinal) &&
                   opsText.Contains("CannotRetreat", StringComparison.Ordinal) &&
                   opsText.Contains("Immobile", StringComparison.Ordinal) &&
                   !opsText.Contains("Seafaring", StringComparison.Ordinal),
                $"Bombard unit must render its real native combat tags only. Got: {opsText}");

            string navalTags = EnginePanelInspector.FormatCombatAbilityTags(navalUnit);
            Assert(navalTags.Contains("Seafaring", StringComparison.Ordinal) &&
                   navalTags.Contains("CoastalVessel", StringComparison.Ordinal) &&
                   navalTags.Contains("ZoneOfControlInescapable", StringComparison.Ordinal) &&
                   navalTags.Contains("Fervor", StringComparison.Ordinal) &&
                   navalTags.Contains("Light", StringComparison.Ordinal) &&
                   navalTags.Contains("CannotAttack", StringComparison.Ordinal),
                $"All broadened combat tags must render faithfully. Got: {navalTags}");

            // Zero fabricated capabilities: non-null empty OwnAbilityTags must NOT inherit army AvailableUnitTags;
            // null OwnAbilityTags may inherit ONLY :EveryUnit (NEVER :AtLeastOne).
            var mixedArmyTags = new List<string> { "Seafaring:EveryUnit", "Settler:AtLeastOne", "Fervor:AtLeastOne" };
            Assert(EnginePanelInspector.FormatCombatAbilityTags(plainUnit, mixedArmyTags) == string.Empty,
                "Unit with explicit empty OwnAbilityTags must never inherit army AvailableUnitTags.");
            string derivedEvery = EnginePanelInspector.FormatCombatAbilityTags(legacyNullTagsUnit, mixedArmyTags);
            Assert(derivedEvery == "Seafaring",
                $"Unit with null OwnAbilityTags may derive ONLY :EveryUnit tags (never :AtLeastOne). Got: '{derivedEvery}'");

            // Standard naval combat army without special ops stays omitted from military/operations,
            // while its roster detail surfaces its real combat ability tags.
            view.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new()
                {
                    ArmyGuid = 6001UL,
                    OwnerEmpireIndex = 0,
                    Column = 5,
                    Row = 5,
                    TileIndex = 105,
                    IsLocked = false,
                    Units = new List<UnitCompleteState> { bombardUnit }
                },
                new()
                {
                    ArmyGuid = 6002UL,
                    OwnerEmpireIndex = 0,
                    Column = 6,
                    Row = 5,
                    TileIndex = 106,
                    IsLocked = false,
                    Units = new List<UnitCompleteState> { navalUnit }
                }
            };
            string opsPanel = EnginePanelInspector.InspectPanel(view, "military", "operations");
            Assert(opsPanel.Contains("armyId=6001", StringComparison.Ordinal) &&
                   opsPanel.Contains("CannotRetaliate", StringComparison.Ordinal) &&
                   !opsPanel.Contains("armyId=6002", StringComparison.Ordinal) &&
                   opsPanel.Contains("Omitted 1 standard combat army", StringComparison.Ordinal),
                $"military/operations must keep standard combat units omitted while showing broadened tags on specialists.\nPanel:\n{opsPanel}");

            string navalRoster = EnginePanelInspector.InspectPanel(view, "military", "6002");
            Assert(navalRoster.Contains("Abilities=[Seafaring, CoastalVessel, ZoneOfControlInescapable, Fervor, Light, CannotAttack]", StringComparison.Ordinal),
                $"Single-army roster detail must surface broadened combat tags for own units.\nDetail:\n{navalRoster}");
        });

        Run("R15B-4: Path parameterization honors HUMANKIND_INSTALL_DIR, HUMANKIND_GAME_DIR, HK_ARENA_RUNS_DIR & HK_ARENA_REPLAYS_DIR cleanly and preserves fallbacks", () =>
        {
            string? origInstall = Environment.GetEnvironmentVariable("HUMANKIND_INSTALL_DIR");
            string? origGame = Environment.GetEnvironmentVariable("HUMANKIND_GAME_DIR");
            string? origRuns = Environment.GetEnvironmentVariable("HK_ARENA_RUNS_DIR");
            string? origReplays = Environment.GetEnvironmentVariable("HK_ARENA_REPLAYS_DIR");
            string tempRoot = Path.Combine(Path.GetTempPath(), "hk_r15b_paths_" + Guid.NewGuid().ToString("N"));
            string installDir = Path.Combine(tempRoot, "install_override");
            string gameDir = Path.Combine(tempRoot, "game_override");
            string bundleDir = Path.Combine(gameDir, "AssetBundles", "MercuryDatabases");
            string bundleFile = Path.Combine(bundleDir, "mercurydatabases.assetbundle");
            string customRuns = Path.Combine(tempRoot, "custom_runs");
            Directory.CreateDirectory(installDir);
            Directory.CreateDirectory(bundleDir);
            File.WriteAllText(bundleFile, "stub");

            try
            {
                // 1. HUMANKIND_INSTALL_DIR takes priority over HUMANKIND_GAME_DIR in OfficialEnglishLocalization.
                Environment.SetEnvironmentVariable("HUMANKIND_INSTALL_DIR", installDir);
                Environment.SetEnvironmentVariable("HUMANKIND_GAME_DIR", gameDir);
                Assert(string.Equals(OfficialEnglishLocalization.ResolveHumankindInstallDir(), installDir, StringComparison.OrdinalIgnoreCase),
                    $"Expected HUMANKIND_INSTALL_DIR '{installDir}', got '{OfficialEnglishLocalization.ResolveHumankindInstallDir()}'.");

                // 2. HUMANKIND_GAME_DIR works when HUMANKIND_INSTALL_DIR is unset (and ResolveMercuryDatabasesBundlePath honors it).
                Environment.SetEnvironmentVariable("HUMANKIND_INSTALL_DIR", null);
                Assert(string.Equals(OfficialEnglishLocalization.ResolveHumankindInstallDir(), gameDir, StringComparison.OrdinalIgnoreCase),
                    $"Expected HUMANKIND_GAME_DIR '{gameDir}', got '{OfficialEnglishLocalization.ResolveHumankindInstallDir()}'.");
                Assert(string.Equals(EnginePanelInspector.ResolveMercuryDatabasesBundlePath(), bundleFile, StringComparison.OrdinalIgnoreCase),
                    $"Expected ResolveMercuryDatabasesBundlePath '{bundleFile}', got '{EnginePanelInspector.ResolveMercuryDatabasesBundlePath()}'.");

                // 3. HK_ARENA_RUNS_DIR overrides ArenaMatchConfig default RunsOutputDirectory, and clearing restores fallback.
                Environment.SetEnvironmentVariable("HK_ARENA_RUNS_DIR", customRuns);
                var cfg = new ArenaMatchConfig();
                Assert(string.Equals(cfg.RunsOutputDirectory, customRuns, StringComparison.OrdinalIgnoreCase),
                    $"Expected ArenaMatchConfig.RunsOutputDirectory '{customRuns}', got '{cfg.RunsOutputDirectory}'.");

                Environment.SetEnvironmentVariable("HK_ARENA_RUNS_DIR", null);
                Assert(string.Equals(ArenaMatchConfig.ResolveDefaultRunsDirectory(), Path.GetFullPath("runs"), StringComparison.OrdinalIgnoreCase),
                    $"Expected default fallback runs dir, got '{ArenaMatchConfig.ResolveDefaultRunsDirectory()}'.");
            }
            finally
            {
                Environment.SetEnvironmentVariable("HUMANKIND_INSTALL_DIR", origInstall);
                Environment.SetEnvironmentVariable("HUMANKIND_GAME_DIR", origGame);
                Environment.SetEnvironmentVariable("HK_ARENA_RUNS_DIR", origRuns);
                Environment.SetEnvironmentVariable("HK_ARENA_REPLAYS_DIR", origReplays);
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true); } catch { }
            }

            // 4. Static contract verification of Directory.Build.props, sweep.py, WebDashboard, OverlayHud, BindingVerifier, MercuryApiDumper, and scripts/*.ps1.
            string root = FindRepoRoot();
            string props = File.ReadAllText(Path.Combine(root, "Directory.Build.props"));
            Assert(props.Contains("HUMANKIND_INSTALL_DIR", StringComparison.Ordinal) &&
                   props.Contains("HUMANKIND_GAME_DIR", StringComparison.Ordinal) &&
                   props.Contains(@".local\HUMANKIND", StringComparison.Ordinal),
                "Directory.Build.props must honor HUMANKIND_INSTALL_DIR / HUMANKIND_GAME_DIR with local fallback.");

            string sweepCs = File.ReadAllText(Path.Combine(root, "tools", "ScenarioBank", "Src", "SweepPort.cs"));
            Assert(sweepCs.Contains("HUMANKIND_INSTALL_DIR", StringComparison.Ordinal) &&
                   sweepCs.Contains("HUMANKIND_GAME_DIR", StringComparison.Ordinal) &&
                   sweepCs.Contains("ResolveGameExe", StringComparison.Ordinal),
                "tools/ScenarioBank/Src/SweepPort.cs must parameterize Humankind.exe path via HUMANKIND_INSTALL_DIR / HUMANKIND_GAME_DIR.");

            string webProg = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.WebDashboard", "Program.cs"));
            Assert(webProg.Contains("--runs", StringComparison.Ordinal) &&
                   webProg.Contains("--replays", StringComparison.Ordinal) &&
                   webProg.Contains("HK_ARENA_RUNS_DIR", StringComparison.Ordinal) &&
                   webProg.Contains("HK_ARENA_REPLAYS_DIR", StringComparison.Ordinal),
                "WebDashboard/Program.cs must honor CLI --runs/--replays above HK_ARENA_RUNS_DIR/HK_ARENA_REPLAYS_DIR above fallback.");

            string overlayProg = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.OverlayHud", "Program.cs"));
            Assert(overlayProg.Contains("HK_ARENA_RUNS_DIR", StringComparison.Ordinal) &&
                   overlayProg.Contains("--runs-dir", StringComparison.Ordinal),
                "OverlayHud/Program.cs must honor --runs-dir above HK_ARENA_RUNS_DIR above fallback.");

            foreach (string relTool in new[] { "tools/BindingVerifier/Program.cs", "tools/MercuryApiDumper/Program.cs" })
            {
                string src = File.ReadAllText(Path.Combine(root, relTool.Replace('/', Path.DirectorySeparatorChar)));
                Assert(src.Contains("HUMANKIND_INSTALL_DIR", StringComparison.Ordinal) &&
                       src.Contains("HUMANKIND_GAME_DIR", StringComparison.Ordinal),
                    $"{relTool} must honor HUMANKIND_INSTALL_DIR / HUMANKIND_GAME_DIR.");
            }

            foreach (string ps1 in new[]
            {
                "scripts/Build-Arena.ps1",
                "scripts/Launch-Arena.ps1",
                "scripts/Start-ArenaHeadless.ps1",
                "scripts/Start-Background.ps1",
                "scripts/Stop-Arena.ps1",
                "scripts/Test-ManualBattleBinding.ps1",
                "scripts/Verify-LiveArena.ps1"
            })
            {
                string src = File.ReadAllText(Path.Combine(root, ps1.Replace('/', Path.DirectorySeparatorChar)));
                Assert(src.Contains("HUMANKIND_INSTALL_DIR", StringComparison.Ordinal) &&
                       src.Contains("HUMANKIND_GAME_DIR", StringComparison.Ordinal),
                    $"{ps1} must honor HUMANKIND_INSTALL_DIR / HUMANKIND_GAME_DIR fallback.");
            }
        });

        Run("R15B-5: Strict <= 970 line caps and zero forbidden symbols across all modified Track B files", () =>
        {
            string root = FindRepoRoot();
            string[] trackBFiles =
            {
                "src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs",
                "src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.Effects.cs",
                "src/HumankindArena.CliHost/Panels/LiveSocietyReadout.cs",
                "src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs",
                "src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs",
                "src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs",
                "src/HumankindArena.CliHost/Panels/ResourceReceipts.cs",
                "src/HumankindArena.CliHost/Panels/ResourceDetail.cs",
                "src/HumankindArena.CliHost/Panels/ResearchTreePanel.cs",
                "src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs",
                "src/HumankindArena.CliHost/Panels/FieldOperationsPanel.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs",
                "src/HumankindArena.CliHost/Panels/Batch2PanelRendering.cs",
                "src/HumankindArena.CliHost/Map/MapCityLens.cs",
                "src/HumankindArena.CliHost/MandatoryDecisionService.cs",
                "src/HumankindArena.CliHost/NarrativeEffects.cs",
                "src/HumankindArena.CliHost/Localization/AssetBundleParser.cs",
                "src/HumankindArena.CliHost/Prompts/Batch2PromptFormatters.cs",
                "src/HumankindArena.CliHost/Prompts/Sections/SocietyAndWondersPromptSection.cs",
                "src/HumankindArena.Orchestrator/OrchestratorConfig.cs",
                "src/HumankindArena.OverlayHud/Program.cs",
                "src/HumankindArena.WebDashboard/Program.cs",
                "tools/BindingVerifier/Program.cs",
                "tools/MercuryApiDumper/Program.cs",
                "src/HumankindArena.Orchestrator/Tests/Round15CliAndPathsTests.cs"
            };

            foreach (string rel in trackBFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Track B file missing: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= 970,
                    $"Track B file {rel} has {lineCount} lines (strict cap <= 970).");

                string code = StripCSharpComments(File.ReadAllText(full));
                bool isToolSchemaDumper = rel.Equals("tools/MercuryApiDumper/Program.cs", StringComparison.Ordinal);
                bool isSelfTest = rel.Equals("src/HumankindArena.Orchestrator/Tests/Round15CliAndPathsTests.cs", StringComparison.Ordinal);
                if (!isToolSchemaDumper && !isSelfTest)
                {
                    Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal),
                        $"{rel} must contain zero LocalEmpire references.");
                    Assert(!code.Contains("EffectMapper", StringComparison.Ordinal),
                        $"{rel} must contain zero EffectMapper references.");
                }
            }
        });
    }
}
