using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    public static void RunDeepRound09CTests(Action<string, Action> run)
    {
        run("DeepR9C-1: Civics panel preserves all decision-critical Civics_Army04_Choice01 (Anti-Imperialists) effects including Frees all your current Vassals and Prohibits action Vassalize Empire across Bridge EffectLines and AssetBundle fallback", () =>
        {
            // (a) Bridge-populated EffectLines (including non-numeric-only decision-critical clauses + CostModifierLines + per-line lore stripping)
            var bridgeView = BuildBaseEra1View();
            bridgeView.Meta.BridgeVersion = "0.6.17";
            bridgeView.Meta.Turn = 356;
            bridgeView.Economy.InfluenceStock = 8500f;
            bridgeView.Economy.InfluenceStockExact = 8500m;
            bridgeView.CultureAndCivics.EnactCivicInfluenceCost = 1240f;
            bridgeView.CultureAndCivics.EnactCivicInfluenceCostExact = 1240m;
            bridgeView.CultureAndCivics.CanAffordEnactCivic = true;
            bridgeView.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Army04",
                    LocalizedName = "Conquered Empires",
                    Status = "Available",
                    CanEnactNow = true,
                    IsReversible = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new()
                        {
                            ChoiceIndex = 0,
                            Name = "Civics_Army04_Choice01",
                            LocalizedName = "Anti-Imperialists",
                            ShiftAxis = "Geopolitical",
                            LocalizedShiftAxis = "Geopolitical",
                            ShiftDelta = 5,
                            IdeologicalShift = "Geopolitical +5",
                            EffectLines = new List<string>
                            {
                                "+20 War Support after winning a Battle against an Imperialist Empire (Our heads can be held high when we fight those who would oppress.)",
                                "+20 InstantBattleWonMoralGain on OtherEmpire (Tag_MajorEmpire_Imperialist)",
                                "Frees all your current Vassals and generates Grievances against Empires with Vassals",
                                "Prohibits action Vassalize Empire"
                            }
                        },
                        new()
                        {
                            ChoiceIndex = 1,
                            Name = "Civics_Army04_Choice02",
                            LocalizedName = "Imperialists",
                            ShiftAxis = "Geopolitical",
                            LocalizedShiftAxis = "Geopolitical",
                            ShiftDelta = -5,
                            IdeologicalShift = "Geopolitical -5",
                            EffectLines = new List<string>
                            {
                                "Frees all your current Vassals and generates Grievances against Empires with Vassals",
                                "Prohibits action Vassalize Empire"
                            },
                            CostModifierLines = new List<string> { "-15% Force Submission Cost" }
                        }
                    }
                }
            };

            string bridgePanel = EnginePanelInspector.InspectPanel(bridgeView, "civics", null);
            Assert(bridgePanel.Contains("+20 War Support after winning a Battle against an Imperialist Empire", StringComparison.Ordinal) &&
                   bridgePanel.Contains("+20 InstantBattleWonMoralGain on OtherEmpire (Tag_MajorEmpire_Imperialist)", StringComparison.Ordinal) &&
                   bridgePanel.Contains("Frees all your current Vassals and generates Grievances against Empires with Vassals", StringComparison.Ordinal) &&
                   bridgePanel.Contains("Prohibits action Vassalize Empire", StringComparison.Ordinal) &&
                   bridgePanel.Contains("-15% Force Submission Cost", StringComparison.Ordinal) &&
                   !bridgePanel.Contains("Our heads can be held high", StringComparison.Ordinal),
                $"Bridge EffectLines/CostModifierLines must keep all 4 Anti-Imperialists effects and strip lore parentheticals.\nPanel:\n{bridgePanel}");

            // Non-numeric-only Bridge EffectLines must NEVER be silently dropped as flavor prose in overview mode
            var nonNumericOnlyView = BuildBaseEra1View();
            nonNumericOnlyView.Meta.BridgeVersion = "0.6.17";
            nonNumericOnlyView.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Army04",
                    LocalizedName = "Conquered Empires",
                    Status = "Available",
                    CanEnactNow = true,
                    IsReversible = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new()
                        {
                            ChoiceIndex = 0,
                            Name = "Civics_Army04_Choice01",
                            LocalizedName = "Anti-Imperialists",
                            ShiftAxis = "Geopolitical",
                            LocalizedShiftAxis = "Geopolitical",
                            ShiftDelta = 5,
                            EffectLines = new List<string>
                            {
                                "Frees all your current Vassals and generates Grievances against Empires with Vassals",
                                "Prohibits action Vassalize Empire"
                            }
                        }
                    }
                }
            };
            string nonNumericPanel = EnginePanelInspector.InspectPanel(nonNumericOnlyView, "civics", null);
            Assert(nonNumericPanel.Contains("Frees all your current Vassals and generates Grievances against Empires with Vassals", StringComparison.Ordinal) &&
                   nonNumericPanel.Contains("Prohibits action Vassalize Empire", StringComparison.Ordinal),
                $"Non-numeric mechanical EffectLines must never be dropped in civics overview.\nPanel:\n{nonNumericPanel}");

            // (b) Live-frame fallback (empty EffectLines): when AssetBundles are installed, MercuryDatabases + en-US localization resolve all 4 Anti-Imperialists lines
            if (!string.IsNullOrWhiteSpace(OfficialEnglishLocalization.TryResolveExactEnKey("%ForceAntiImperialism")))
            {
                var liveFallbackView = BuildBaseEra1View();
                liveFallbackView.Meta.BridgeVersion = "0.6.17";
                liveFallbackView.Meta.Turn = 356;
                liveFallbackView.CultureAndCivics.Civics = new List<CivicStateDto>
                {
                    new()
                    {
                        DefinitionName = "Civics_Army04",
                        LocalizedName = "Conquered Empires",
                        Status = "Available",
                        CanEnactNow = true,
                        IsReversible = true,
                        Choices = new List<CivicChoiceDto>
                        {
                            new() { ChoiceIndex = 0, Name = "Civics_Army04_Choice01", LocalizedName = "Anti-Imperialists", ShiftAxis = "Geopolitical", LocalizedShiftAxis = "Geopolitical", ShiftDelta = 5 },
                            new() { ChoiceIndex = 1, Name = "Civics_Army04_Choice02", LocalizedName = "Imperialists", ShiftAxis = "Geopolitical", LocalizedShiftAxis = "Geopolitical", ShiftDelta = -5 }
                        }
                    }
                };
                string livePanel = EnginePanelInspector.InspectPanel(liveFallbackView, "civics", null);
                Assert(livePanel.Contains("+20 War Support after winning a Battle against an Imperialist Empire", StringComparison.Ordinal) &&
                       livePanel.Contains("+20 InstantBattleWonMoralGain", StringComparison.Ordinal) &&
                       livePanel.Contains("Frees all your current Vassals and generates Grievances against Empires with Vassals", StringComparison.Ordinal) &&
                       livePanel.Contains("Prohibits action Vassalize Empire", StringComparison.Ordinal) &&
                       !livePanel.Contains("Our heads can be held high", StringComparison.Ordinal),
                    $"Live AssetBundle fallback for Civics_Army04_Choice01 must include all 4 decision-critical effects without flavor lore.\nPanel:\n{livePanel}");
            }
        });

        run("DeepR9C-2: Civics_Government02_Choice01 (Small Council) renders untruncated with zero mid-token CityC cut, and TruncateAtCleanBoundary never slices mid-word or mid-parenthetical", () =>
        {
            const string fullSmallCouncil = "+1 CityCap, +1% Food per CityCount on Cities, +1% Industry per CityCount on Cities, +1% MoneyNet per CityCount on Cities, +1% Science per CityCount on Cities";

            // (a) Live fallback / Bridge view renders complete Small Council without truncation
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.Turn = 356;
            view.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Government02",
                    LocalizedName = "Leadership",
                    Status = "Enacted",
                    ActiveChoiceName = "Civics_Government02_Choice01",
                    LocalizedActiveChoiceName = "Small Council",
                    IsReversible = true,
                    CancelFailureFlags = "None",
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Government02_Choice01", LocalizedName = "Small Council", ShiftAxis = "Order", LocalizedShiftAxis = "Order", ShiftDelta = -3 },
                        new() { ChoiceIndex = 1, Name = "Civics_Government02_Choice02", LocalizedName = "Autarch", ShiftAxis = "Order", LocalizedShiftAxis = "Order", ShiftDelta = 3 }
                    }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "civics", null);
            string? resolved = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Government02_Choice01", 1000, includeFlavorLore: false);
            if (!string.IsNullOrWhiteSpace(resolved) && resolved.Contains("MoneyNet", StringComparison.Ordinal))
            {
                Assert(panel.Contains("+1% MoneyNet per CityCount on Cities", StringComparison.Ordinal) &&
                       panel.Contains("+1% Science per CityCount on Cities", StringComparison.Ordinal) &&
                       !panel.Contains("per CityC...", StringComparison.Ordinal) &&
                       !panel.Contains("per CityC…", StringComparison.Ordinal) &&
                       !panel.Contains("wisest heads to give good counsel", StringComparison.OrdinalIgnoreCase),
                    $"Small Council must render full mechanical effects without mid-token CityC truncation or flavor prose.\nPanel:\n{panel}");
            }

            // (b) Even when a tight safety clamp is explicitly exercised, TruncateAtCleanBoundary cuts ONLY at clean clause/word boundaries
            string clamped109 = EnginePanelInspector.TruncateAtCleanBoundary(fullSmallCouncil, 109);
            Assert(!clamped109.Contains("CityC…", StringComparison.Ordinal) &&
                   !clamped109.Contains("CityCo…", StringComparison.Ordinal) &&
                   clamped109.EndsWith("on Cities…", StringComparison.Ordinal) &&
                   clamped109.Length <= 109,
                $"TruncateAtCleanBoundary(109) must cut at comma/word boundary, never mid-token CityC. Got: {clamped109}");

            string withParen = "+20 InstantBattleWonMoralGain on OtherEmpire (Tag_MajorEmpire_Imperialist); Frees all your current Vassals";
            string clampedParen = EnginePanelInspector.TruncateAtCleanBoundary(withParen, 62);
            int openCount = clampedParen.Count(c => c == '(');
            int closeCount = clampedParen.Count(c => c == ')');
            Assert(openCount == closeCount &&
                   clampedParen.Contains("(Tag_MajorEmpire_Imperialist)", StringComparison.Ordinal) &&
                   clampedParen.EndsWith(")…", StringComparison.Ordinal),
                $"TruncateAtCleanBoundary must close short mechanical parentheticals cleanly instead of cutting mid-token. Got: {clampedParen}");

            string longParen = "+20 War Support (VeryLongConditionTagThatExceedsFortyEightCharsBeyondTheCutBoundaryWithoutClosingSoon) extra";
            string clampedLongParen = EnginePanelInspector.TruncateAtCleanBoundary(longParen, 24);
            Assert(clampedLongParen.Count(c => c == '(') == clampedLongParen.Count(c => c == ')') &&
                   !clampedLongParen.Contains("VeryLong", StringComparison.Ordinal),
                $"TruncateAtCleanBoundary must back up before an unclosed long parenthetical. Got: {clampedLongParen}");
        });

        run("DeepR9C-3: cities/<cityId>:catalog and :compact strip truncated mid-word flavor prose (Tech Park Blue-sky thinking is en..., Library, Airport, Exhibition Hall) while preserving 100% of gameplay yields, slots, adjacency, repeatable effects, and unit modifiers", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.BridgeVersion = "0.6.17";
            view.Meta.WorldWidth = 76;
            view.Meta.WorldHeight = 40;
            var city = view.Settlements[0];
            city.SettlementGuid = 818UL;
            city.Name = "Assur";
            city.Status = "City";
            city.MainTerritoryIndex = 3;
            city.AttachedTerritoryIndices = new List<int> { 3 };
            city.Yields.Industry = 400f;
            city.ConstructionQueue.Clear();
            int tile = 10 * 76 + 15;
            view.Map.ExploredTerritories = new List<TerritoryCompleteState> { new() { TerritoryIndex = 3, OwnerEmpireIndex = 0 } };
            view.Map.ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = tile, Column = 15, Row = 10, TerritoryIndex = 3, TerrainType = "Grassland", VisibilityState = "Visible" }
            };
            var validOpts = new List<DistrictPlacementOptionDto>
            {
                new() { TileIndex = tile, Column = 15, Row = 10, TerritoryIndex = 3, RawTileFims = new FimsDto { Science = 3f } }
            };

            city.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Infrastructure_Science_Family03_04",
                    LocalizedName = "Tech Park",
                    Category = "Infrastructure",
                    IsAvailable = true,
                    FailureFlags = "None",
                    ProductionCost = 1800f,
                    BuyoutWithMoneyCost = 5400f,
                    ImmediateCityGainLines = new List<PropertyBreakdownLineDto> { new() { Label = "ScienceNet", Gain = 24f } }
                },
                new()
                {
                    DefinitionName = "Infrastructure_Science_Family04_01",
                    LocalizedName = "Library",
                    Category = "Infrastructure",
                    IsAvailable = true,
                    FailureFlags = "None",
                    ProductionCost = 220f,
                    BuyoutWithMoneyCost = 700f
                },
                new()
                {
                    DefinitionName = "Infrastructure_PublicOrder_Family06_01",
                    LocalizedName = "Exhibition Hall",
                    Category = "Infrastructure",
                    IsAvailable = true,
                    FailureFlags = "None",
                    ProductionCost = 900f,
                    BuyoutWithMoneyCost = 2700f
                },
                new()
                {
                    DefinitionName = "Extension_Base_Airport",
                    LocalizedName = "Airport",
                    Category = "Extension",
                    IsAvailable = true,
                    FailureFlags = "None",
                    ProductionCost = 1200f,
                    BuyoutWithMoneyCost = 3600f,
                    ValidPlacementTiles = validOpts,
                    ValidPlacementTilesTotalCount = 1,
                    ValidPlacementTileOrder = "EngineTerritoryOrder"
                },
                new()
                {
                    DefinitionName = "Repeatable_Science",
                    LocalizedName = "Science Ceremony",
                    Category = "Repeatable",
                    IsAvailable = true,
                    FailureFlags = "None",
                    ProductionCost = 600f
                },
                new()
                {
                    DefinitionName = "Infrastructure_Science_Family03_04",
                    LocalizedName = "Tech Park Locked",
                    Category = "Infrastructure",
                    IsAvailable = false,
                    FailureFlags = "DescriptorNotUseful",
                    EffectLines = new List<string>
                    {
                        "+2 Science per Researcher (Science Specialist) (Blue-sky thinking is encouraged at the tech park, and with enough skilled la...",
                        "+4 Combat Strength vs Armored Units (An inspiring tale of brave soldiers marching under banners.)"
                    }
                }
            };

            string fullCatalog = EnginePanelInspector.FormatCitySelectableBuildMenu(city, view, maxCandidatesPerDistrict: 4, categoryFilter: "catalog", compactMode: false);
            string compactCatalog = EnginePanelInspector.FormatCitySelectableBuildMenu(city, view, maxCandidatesPerDistrict: 2, categoryFilter: "catalog", compactMode: true);

            // Zero truncated or raw flavor prose anywhere in full OR compact catalog
            foreach (string forbidden in new[]
                     {
                         "Blue-sky thinking", "is en...", "Magnets for philosophical", "Permitting the rapid deployment",
                         "brightest lights of the arts and sciences", "An inspiring tale of brave soldiers"
                     })
            {
                Assert(!fullCatalog.Contains(forbidden, StringComparison.OrdinalIgnoreCase) &&
                       !compactCatalog.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                    $"Catalog must strip flavor lore '{forbidden}'.\nFull:\n{fullCatalog}\nCompact:\n{compactCatalog}");
            }

            // Preserves live mechanical EffectLines (both specialist yield & unit combat modifier) cleanly
            Assert(fullCatalog.Contains("+2 Science per Researcher (Science Specialist)", StringComparison.Ordinal) &&
                   fullCatalog.Contains("+4 Combat Strength vs Armored Units", StringComparison.Ordinal),
                $"Catalog must preserve gameplay yields and combat modifiers after stripping lore parentheticals.\nFull:\n{fullCatalog}");

            // When AssetBundles are installed, Tech Park keeps all 4 mechanical lines cleanly without flavor prose
            string? techParkDesc = EnginePanelInspector.FormatCatalogItemDescription("Infrastructure_Science_Family03_04", 280);
            if (!string.IsNullOrWhiteSpace(techParkDesc))
            {
                string strat07Title = OfficialEnglishLocalization.ResolveOfficialTitle("Strategic07") ?? "Aluminium";
                Assert(techParkDesc.Contains("+2 Science per Researcher (Science Specialist)", StringComparison.Ordinal) &&
                       techParkDesc.Contains("+3 Science Workplace Slot (Researcher slot)", StringComparison.Ordinal) &&
                       techParkDesc.Contains($"{strat07Title} Strategic Access (Strategic07)", StringComparison.Ordinal) &&
                       techParkDesc.Contains("+2 Pollution/t", StringComparison.Ordinal) &&
                       !techParkDesc.Contains("Blue-sky", StringComparison.OrdinalIgnoreCase),
                    $"Tech Park catalog description must retain all 4 mechanical modifiers with zero flavor lore. Got: {techParkDesc}");
            }

            // Pure flavor lore fallback with no mechanical descriptor returns null
            Assert(EnginePanelInspector.FormatCatalogItemDescription("Infrastructure_PublicOrder_Family06_01", 280) == null ||
                   !EnginePanelInspector.FormatCatalogItemDescription("Infrastructure_PublicOrder_Family06_01", 280)!.Contains("brightest lights", StringComparison.OrdinalIgnoreCase),
                "Pure-flavor catalog items without mechanical descriptors must never emit lore prose.");
        });

        run("DeepR9C-4: Existing civic compaction & warning invariants stay intact (pure-flavor EffectLines suppressed, Civics_Economy01 Pure Ideological Shift legend, Patrol #61 Vassal Colonies, Patrol #79 Secularism)", () =>
        {
            var view = BuildBaseEra1View();
            view.CultureAndCivics.Civics = new List<CivicStateDto>
            {
                new()
                {
                    DefinitionName = "Civics_Economy01",
                    LocalizedName = "Fundamental Values",
                    Status = "Available",
                    CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Economy01_Choice01", LocalizedName = "Public Security", IdeologicalShift = "Order +3" },
                        new() { ChoiceIndex = 1, Name = "Civics_Economy01_Choice02", LocalizedName = "Public Happiness", IdeologicalShift = "Order -3" }
                    }
                },
                new()
                {
                    DefinitionName = "Civics_Society02",
                    LocalizedName = "Colonization",
                    Status = "Available",
                    CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Society02_Choice01", LocalizedName = "Vassal Colonies", IdeologicalShift = "Geopolitical -5" },
                        new() { ChoiceIndex = 1, Name = "Civics_Society02_Choice02", LocalizedName = "Naturalized Colonies", IdeologicalShift = "Geopolitical +5", EffectLines = new() { "Pure flavor prose describing historic customs without any gameplay bonus at all." } }
                    }
                },
                new()
                {
                    DefinitionName = "Civics_Religion04",
                    LocalizedName = "Religious Minorities",
                    Status = "Enacted",
                    ActiveChoiceName = "Civics_Religion04_Choice01",
                    LocalizedActiveChoiceName = "Taxed Minorities"
                },
                new()
                {
                    DefinitionName = "Civics_Religion06",
                    LocalizedName = "Irreligion",
                    Status = "Available",
                    CanEnactNow = true,
                    Choices = new List<CivicChoiceDto>
                    {
                        new() { ChoiceIndex = 0, Name = "Civics_Religion06_Choice01", LocalizedName = "Secularism" },
                        new() { ChoiceIndex = 1, Name = "Civics_Religion06_Choice02", LocalizedName = "State Atheism" }
                    }
                }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "civics", null);
            Assert(panel.Contains("Pure Ideological Shift", StringComparison.Ordinal) &&
                   !panel.Contains("Pure flavor prose describing", StringComparison.Ordinal) &&
                   panel.Contains("ABANDONS CURRENT STATE RELIGION (`AbandonReligion`)", StringComparison.Ordinal) &&
                   panel.Contains("Taxed Minorities", StringComparison.Ordinal),
                $"Existing civic legend, pure-flavor suppression, and Secularism warning invariants regressed.\nPanel:\n{panel}");

            string? vassalDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Civics_Society02_Choice01", 1000, includeFlavorLore: false);
            if (!string.IsNullOrWhiteSpace(vassalDesc) && vassalDesc.Length > 280)
            {
                bool hasForeignContinentScope =
                    panel.Contains("Foreign Continent", StringComparison.OrdinalIgnoreCase) ||
                    panel.Contains("Not On Original Continent", StringComparison.OrdinalIgnoreCase) ||
                    panel.Contains("NotOnOriginalContinent", StringComparison.Ordinal);
                Assert(hasForeignContinentScope &&
                       !panel.Contains("StabilityTarget o...", StringComparison.Ordinal),
                    $"Patrol #61 (#590) Vassal Colonies must stay untruncated.\nPanel:\n{panel}");
            }
        });

        run("DeepR9C-5: Source contracts enforce zero LocalEmpire/EffectMapper, includeFlavorLore:false on every ResolveOfficialDescription call in civics & catalog panels, and strict <= 975 line caps", () =>
        {
            string relCiv = V065Code("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs");
            string catalog = V065Code("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs");

            foreach (var (name, code) in new[] { ("ReligionAndCivicsPanels.cs", relCiv), ("CityBuildMenuFormatters.cs", catalog) })
            {
                Assert(!code.Contains("LocalEmpire", StringComparison.Ordinal) &&
                       !code.Contains("EffectMapper", StringComparison.Ordinal),
                    $"{name} must contain ZERO LocalEmpire or EffectMapper references.");

                foreach (Match m in Regex.Matches(code, @"ResolveOfficialDescription\([^;]*\)", RegexOptions.CultureInvariant))
                {
                    Assert(m.Value.Contains("includeFlavorLore: false", StringComparison.Ordinal),
                        $"{name} has a ResolveOfficialDescription call missing includeFlavorLore: false -> {m.Value}");
                }
            }

            Assert(relCiv.Contains("ResolveCivicChoiceEffects", StringComparison.Ordinal) &&
                   relCiv.Contains("TruncateAtCleanBoundary", StringComparison.Ordinal) &&
                   relCiv.Contains("StripFlavorLoreParenthetical", StringComparison.Ordinal),
                "ReligionAndCivicsPanels.cs must wire ResolveCivicChoiceEffects, TruncateAtCleanBoundary, and StripFlavorLoreParenthetical.");

            Assert(catalog.Contains("FormatCatalogItemDescription", StringComparison.Ordinal) &&
                   catalog.Contains("TruncateAtCleanBoundary", StringComparison.Ordinal) &&
                   catalog.Contains("StripFlavorLoreParenthetical", StringComparison.Ordinal),
                "CityBuildMenuFormatters.cs must wire FormatCatalogItemDescription, TruncateAtCleanBoundary, and StripFlavorLoreParenthetical.");

            foreach (var (relPath, cap) in new[]
                     {
                         ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 975),
                         ("src/HumankindArena.CliHost/Panels/CityBuildMenuFormatters.cs", 975),
                         ("src/HumankindArena.Orchestrator/Tests/DeepRound09CCivicsAndCatalogEffectsTests.cs", 975)
                     })
            {
                Assert(V065FileExists(relPath), $"Missing Round 9C file: {relPath}");
                int lines = V065LineCount(relPath);
                Assert(lines > 0 && lines <= cap, $"{relPath} exceeds line cap {cap} ({lines} lines).");
            }
        });
    }
}
