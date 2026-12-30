using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunPatrolTests_116_Plus(Action<string, Action> Run)
    {
        Run("116. Patrol #81 (#682-#683): National Project CheckRadius Placement Preservation & Superlinear Trade Link Upkeep Clarity", () =>
        {
            var npView = BuildBaseEra1View();
            const int w = 76;
            npView.Meta.WorldWidth = w;
            npView.Meta.WorldHeight = 40;
            int tile18_22 = 22 * w + 18;
            int tile7_26 = 26 * w + 7;
            int tile14_4 = 4 * w + 14;
            int tile13_2 = 2 * w + 13; // Bogus unfiltered tile outside National Project ExclusionRadius!

            var iol = npView.Settlements[0];
            iol.SettlementGuid = 3544;
            iol.Name = "Iol";
            iol.MainTerritoryIndex = 27;
            iol.AttachedTerritoryIndices = new() { 27, 29, 23, 0 };

            var spaceStation = new AvailableConstructionDto
            {
                DefinitionName = "Extension_NationalProject_SpaceRace_Level1",
                LocalizedName = "Space Station",
                Category = "NationalProject",
                IsAvailable = true,
                FailureFlags = "None",
                ProductionCost = 2500f,
                ExactTurnsToBuild = 3,
                ValidPlacementTiles = new()
                {
                    new() { TileIndex = tile18_22, Column = 18, Row = 22, TerritoryIndex = 29 },
                    new() { TileIndex = tile7_26, Column = 7, Row = 26, TerritoryIndex = 23 },
                    new() { TileIndex = tile14_4, Column = 14, Row = 4, TerritoryIndex = 0 }
                }
            };
            var regularQuarter = new AvailableConstructionDto
            {
                DefinitionName = "Extension_Base_Food",
                LocalizedName = "Farmers Quarter",
                Category = "ExtensionDistrict",
                IsAvailable = true
            };
            iol.AvailableConstructions = new() { spaceStation, regularQuarter };

            npView.Map.ExploredHexTiles = new()
            {
                new() { TileIndex = tile18_22, Column = 18, Row = 22, TerritoryIndex = 29, TerrainType = "TerrainType_Grassland", VisibilityState = "LiveVisible" },
                new() { TileIndex = tile7_26, Column = 7, Row = 26, TerritoryIndex = 23, TerrainType = "TerrainType_Plains", VisibilityState = "LiveVisible" },
                new() { TileIndex = tile14_4, Column = 14, Row = 4, TerritoryIndex = 0, TerrainType = "TerrainType_Tundra", VisibilityState = "LiveVisible" },
                new() { TileIndex = tile13_2, Column = 13, Row = 2, TerritoryIndex = 0, TerrainType = "TerrainType_Sterile", VisibilityState = "LiveVisible" }
            };

            // (a) IsNationalProjectDefinition identifies National Projects cleanly without matching regular districts
            Assert(InspectionAndMetaToolHandler.IsNationalProjectDefinition(spaceStation) &&
                   !InspectionAndMetaToolHandler.IsNationalProjectDefinition(regularQuarter),
                "#682 IsNationalProjectDefinition classification failed.");

            // (b) ApplyLivePlacementPreviewTiles must NEVER expand National Project tiles with unfiltered RequestDistrictPlacementEvaluation tiles (e.g. (13,2))
            var unfilteredFromEval = new List<DistrictPlacementOptionDto>
            {
                new() { TileIndex = tile13_2, Column = 13, Row = 2, TerritoryIndex = 0, HasExactEngineBreakdown = true },
                new() { TileIndex = tile18_22, Column = 18, Row = 22, TerritoryIndex = 29, HasExactEngineBreakdown = true },
                new() { TileIndex = tile7_26, Column = 7, Row = 26, TerritoryIndex = 23, HasExactEngineBreakdown = true },
                new() { TileIndex = tile14_4, Column = 14, Row = 4, TerritoryIndex = 0, HasExactEngineBreakdown = true },
                new() { TileIndex = 5 * w + 10, Column = 10, Row = 5, TerritoryIndex = 0, HasExactEngineBreakdown = true }
            };
            InspectionAndMetaToolHandler.ApplyLivePlacementPreviewTiles(spaceStation, unfilteredFromEval);
            Assert(spaceStation.ValidPlacementTiles.Count == 3 &&
                   spaceStation.ValidPlacementTiles.Any(t => t.TileIndex == tile18_22) &&
                   spaceStation.ValidPlacementTiles.Any(t => t.TileIndex == tile7_26) &&
                   spaceStation.ValidPlacementTiles.Any(t => t.TileIndex == tile14_4) &&
                   !spaceStation.ValidPlacementTiles.Any(t => t.TileIndex == tile13_2),
                $"#682 ApplyLivePlacementPreviewTiles must strictly intersect National Project tiles (expected 3, got {spaceStation.ValidPlacementTiles.Count}).");

            // (c) map_city(compact=true) reports exact 3 valid hexes, excludes (13,2), and displays National Project ExclusionRadius rule
            string mcCompact = LiveMapDatabase.ExecuteMapCity(npView, "3544", "Extension_NationalProject_SpaceRace_Level1", compact: true);
            Assert(mcCompact.Contains("TotalValidHexes=`3`") &&
                   mcCompact.Contains("(18,22)") &&
                   mcCompact.Contains("(7,26)") &&
                   mcCompact.Contains("(14,4)") &&
                   !mcCompact.Contains("(13,2)") &&
                   mcCompact.Contains("National Project Exclusion Radius (`CheckRadius`)"),
                $"#682 map_city compact National Project preview failed.\nOutput:\n{mcCompact}");

            // (d) DescribeInvalidPlacementHexReason gives explicit National Project ExclusionRadius diagnostic for rejected hexes like (13,2)
            string invalidReason = EditableQueueToolHandler.DescribeInvalidPlacementHexReason(iol, spaceStation, tile13_2, "add");
            Assert(invalidReason.Contains("National Project `ExclusionRadius`") && invalidReason.Contains("CheckRadius"),
                $"#682 National Project invalid placement reason failed. Got: {invalidReason}");

            // (e) #683: Diplomacy panel clarifies NextNewTypeLinkUpkeep is for next +1 distinct type and escalates superlinearly per added type
            npView.Diplomacy.MajorRelations = new()
            {
                new()
                {
                    OtherEmpireIndex = 2, OtherEmpireName = "Australians", DiplomaticState = "Peace", ActiveAgreements = "AllResourceTrade",
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Valid", IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        CurrentUpkeep = 34.7f, IncreaseResourceUpkeep = 50.4f, DecreaseResourceUpkeep = 21.0f
                    }
                }
            };
            string dip683 = EnginePanelInspector.InspectPanel(npView, "diplomacy", "2");
            Assert(dip683.Contains("scales superlinearly — escalating per added type") &&
                   dip683.Contains("reflects the next +1 distinct type only and recomputes upward after each new type"),
                $"#683 superlinear trade link upkeep clarity failed.\nPanel:\n{dip683}");
        });

        Run("117. Patrol #82 (#684): map_city Missing-Catalog Reason Distinguishes NoValidPlacementHexesInCity & OnePerTerritoryCapReached vs Era/Culture/Civic Lock", () =>
        {
            var ksView = BuildBaseEra1View();
            ksView.Settlements = new()
            {
                new SettlementCompleteState
                {
                    SettlementGuid = 805, Name = "Babylon", Status = "City", MainTerritoryIndex = 43, AttachedTerritoryIndices = new() { 43 },
                    AvailableConstructions = new()
                    {
                        new() { DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", Category = "ExtensionDistrict", IsAvailable = true }
                    }
                },
                new SettlementCompleteState
                {
                    SettlementGuid = 3754, Name = "Koumbi Saleh", Status = "City", MainTerritoryIndex = 4, AttachedTerritoryIndices = new() { 4 },
                    Districts = new()
                    {
                        new() { DefinitionName = "Extension_Base_CityCenter", DistrictType = "Extension", TileIndex = 100 },
                        new() { DefinitionName = "Extension_Base_Food", DistrictType = "Extension", TileIndex = 101 },
                        new() { DefinitionName = "Extension_Base_Food", DistrictType = "Extension", TileIndex = 102 },
                        new() { DefinitionName = "Extension_Base_Harbour", DistrictType = "Extension", TileIndex = 103 }
                    },
                    AvailableConstructions = new()
                    {
                        new() { DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", Category = "ExtensionDistrict", IsAvailable = true }
                    }
                }
            };

            string foodMissing = LiveMapDatabase.ExecuteMapCity(ksView, "3754", "Extension_Base_Food", compact: true);
            string harborMissing = LiveMapDatabase.ExecuteMapCity(ksView, "3754", "Extension_Base_Harbour", compact: true);
            Assert(foodMissing.Contains("CatalogReason=NoValidPlacementHexesInCity(") &&
                   foodMissing.Contains("NOT permanently locked; 2 copy(ies) already built here") &&
                   foodMissing.Contains("SameDistrictAlreadyBuilt") &&
                   !foodMissing.Contains("NotInCityCatalog(Era/Culture/Civic/UniqueLocked)") &&
                   harborMissing.Contains("CatalogReason=OnePerTerritoryCapReached(1/1 territory(ies) already have a built or queued copy)"),
                $"#684 missing-catalog reason classification failed.\nFood:\n{foodMissing}\nHarbor:\n{harborMissing}");
        });

        Run("118. Patrol #83 (#685): city_buyout Mounts From Round 1 on Affordable AvailableConstructions & Mid-Turn Dynamic Palette Additions Emit Explicit Notice", () =>
        {
            // (a) City with expensive queued rows (2954, 4671) but affordable available Makers Quarter (963 <= 1127.8) mounts city_buyout immediately in Round 1
            var bView = BuildBaseEra1View();
            bView.Economy.MoneyStock = 1127.8f;
            bView.Settlements[0].Status = "City";
            bView.Settlements[0].ConstructionQueue = new()
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Science_Family01_02", BuyoutMoneyCost = 2954f, BuyoutPopulationCost = 0f },
                new() { QueueIndex = 1, DefinitionName = "Infrastructure_Money_Family04_02", BuyoutMoneyCost = 4671f, BuyoutPopulationCost = 0f }
            };
            bView.Settlements[0].AvailableConstructions = new()
            {
                new() { DefinitionName = "Extension_Base_Industry", LocalizedName = "Makers Quarter", IsAvailable = true, CanBeBoughtOutWithMoney = true, MoneyInstantCost = 0f, BuyoutWithMoneyCost = 963f }
            };
            var palAvail = TurnToolCatalog.EvaluateDynamicPalette(bView, new HashSet<string>());
            Assert(palAvail.ActiveToolNames.Contains("city_buyout"),
                "#685 city_buyout must mount from Round 1 when an IsAvailable constructible has BuyoutWithMoneyCost <= MoneyStock.");

            // (b) When treasury is below all queued & available buyout costs (e.g. 50 Money), city_buyout stays cleanly excluded; once Money rises mid-turn, FormatNewlyMountedToolsNotice announces city_buyout
            bView.Economy.MoneyStock = 50f;
            var palPoor = TurnToolCatalog.EvaluateDynamicPalette(bView, new HashSet<string>());
            Assert(!palPoor.ActiveToolNames.Contains("city_buyout") &&
                   palPoor.ExcludedToolsWithReason.TryGetValue("city_buyout", out var exReason) &&
                   exReason == "NoAffordableQueuedOrAvailableCityBuyout",
                $"#685 city_buyout should be excluded when unaffordable (got reason='{palPoor.ExcludedToolsWithReason.GetValueOrDefault("city_buyout")}').");

            string? mountNotice = EmpireTurnToolSession.FormatNewlyMountedToolsNotice(palPoor, palAvail);
            string? sameNotice = EmpireTurnToolSession.FormatNewlyMountedToolsNotice(palAvail, palAvail);
            Assert(mountNotice != null &&
                   mountNotice.Contains("[Dynamic Palette Update") &&
                   mountNotice.Contains("`city_buyout`") &&
                   sameNotice == null,
                $"#685 FormatNewlyMountedToolsNotice failed: mount='{mountNotice}', same='{sameNotice}'");
        });

        Run("119. Patrol #84 (#686-#688): Era Star Permanent-On-First-Crossing Manual Rule & Infrastructure Native %InfrastructureGainsNoGain Zero-Gain Notice", () =>
        {
            // (a) #686: manuals/00 and manuals/01 explicitly state Era Star tiers & Fame are permanently awarded on first crossing (never revoked) and timed statuses (Feast) count normally
            var manuals84 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string m00 = manuals84.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            string m01 = manuals84.ReadChapter("01")?.MarkdownContent ?? string.Empty;
            Assert(m00.Contains("immediately and permanently awards") &&
                   m00.Contains("NEVER revoked") &&
                   m00.Contains("Status_City_RepeatableFood") &&
                   m01.Contains("instantaneously and permanently on the first crossing") &&
                   m01.Contains("NEVER revoked"),
                "#686 manuals/00 and manuals/01 must document permanent instant Era Star award on first crossing.");

            // (b) #688: When Bridge v0.5.10+ populates ImmediateCityGainLines on a city, 0-gain infras (e.g. Artificial Reservoirs) display native %InfrastructureGainsNoGain notice; *FromTerrain maps cleanly; older Bridge mocks stay silent
            var gView = BuildBaseEra1View();
            gView.Settlements[0].SettlementGuid = 790;
            gView.Settlements[0].Name = "Harappa";
            gView.Settlements[0].AvailableConstructions = new()
            {
                new()
                {
                    DefinitionName = "Infrastructure_Food_Family02_01", LocalizedName = "Fertilizer Plant", Category = "SettlementImprovement",
                    IsAvailable = true, ProductionCost = 1000f, BuyoutWithMoneyCost = 3500f,
                    ImmediateCityGainLines = new() { new() { Label = "GrowthNet", Gain = 69.7f } }
                },
                new()
                {
                    DefinitionName = "Infrastructure_Industry_Family03_02", LocalizedName = "Conveyor Belt", Category = "SettlementImprovement",
                    IsAvailable = true, ProductionCost = 1200f, BuyoutWithMoneyCost = 4200f,
                    ImmediateCityGainLines = new() { new() { Label = "IndustryFromTerrain", Gain = 12f } }
                },
                new()
                {
                    DefinitionName = "Infrastructure_Food_Family04_02", LocalizedName = "Artificial Reservoirs", Category = "SettlementImprovement",
                    IsAvailable = true, ProductionCost = 400f, BuyoutWithMoneyCost = 1400f,
                    ImmediateCityGainLines = new()
                }
            };
            string menu84 = EnginePanelInspector.FormatCitySelectableBuildMenu(gView.Settlements[0], gView, 4);
            string map84 = LiveMapDatabase.ExecuteMapCity(gView, "790", "Infrastructure_Food_Family04_02", compact: true);
            string arMenuLine = menu84.Split('\n').FirstOrDefault(l => l.Contains("Infrastructure_Food_Family04_02")) ?? string.Empty;
            string cbMenuLine = menu84.Split('\n').FirstOrDefault(l => l.Contains("Infrastructure_Industry_Family03_02")) ?? string.Empty;
            Assert(arMenuLine.Contains("EngineGain=`None` (`Resource yields would not be affected by this Infrastructure right now`)") &&
                   map84.Contains("EngineGain=`None` (`Resource yields would not be affected by this Infrastructure right now`)") &&
                   cbMenuLine.Contains("+12 Industry (Terrain)"),
                $"#688 Infrastructure zero-gain / terrain-gain formatting failed.\nAR Menu: {arMenuLine}\nCB Menu: {cbMenuLine}\nMap: {map84}");

            // Backward-compat: when NO infra on the city has ImmediateCityGainLines (e.g. older Bridge / mock), do NOT emit EngineGain=None
            gView.Settlements[0].AvailableConstructions.RemoveRange(0, 2);
            string legacyMenu = EnginePanelInspector.FormatCitySelectableBuildMenu(gView.Settlements[0], gView, 4);
            Assert(!legacyMenu.Contains("EngineGain=`None`"),
                $"#688 legacy mock without Bridge infra gains must not emit false EngineGain=None.\nGot:\n{legacyMenu}");
        });

        Run("120. Systemic Upgrade: Unified Breakdown Humanizer (All 114+ Modifier Families), Resource01..08 Strategic Label Fix, [TBD_*] Strip, Complete Infra Gain Labels & Anti-Cheat Parity Charter", () =>
        {
            // (a) Unified breakdown humanizer covers Luxury Exploitation/Per-Copy/Wondrous, Ideology, LegacyTrait, Status, Embassy, GameEffect_* across BOTH panels AND [L2.3]/[L2.4] prompts
            string lblExp = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_Exploitation_Resource21");
            string lblPer = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_Resource21");
            string lblWon = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_WondrousResource18");
            string lblIdeo = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_Ideology_Economic_Left02");
            string lblNeo = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_LegacyTrait_Era0_Industry");
            string lblAff = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_LegacyTrait_Era4_Upgrade_Builder");
            string lblSt = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_Status_City_ScienceInvestment14");
            string lblEmb = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmbassyBonus_CulturalAgreement");
            string lblCap = EnginePanelInspector.FormatBreakdownModifierLabel("GameEffect_CityFlags_Capital");
            string lblOver = EnginePanelInspector.FormatBreakdownModifierLabel("GameEffect_City_Overpopulated");
            string lblWp = EnginePanelInspector.FormatBreakdownModifierLabel("GameEffect_FIMS_Workplaces");
            Assert(lblExp.Contains("Incense") && lblExp.Contains("(Effect_EmpireBonus_Exploitation_Resource21)") &&
                   lblPer.Contains("Incense Per-Copy Bonus") &&
                   lblWon.Contains("Wondrous Bonus") &&
                   lblIdeo.Contains("Ideology: Economy [Left Extreme]") &&
                   lblNeo.Contains("Wattle and Daub (Effect_LegacyTrait_Era0_Industry)") &&
                   lblAff.Contains("Era 4 Builder Affinity Bonus") &&
                   lblSt.Contains("Science Investment") &&
                   lblEmb.Contains("Embassy: Cultural Agreement") &&
                   lblCap.Contains("Capital City (GameEffect_CityFlags_Capital)") &&
                   lblOver.Contains("Overpopulation Penalty (GameEffect_City_Overpopulated)") &&
                   lblWp.Contains("City Workplaces / Specialists (GameEffect_FIMS_Workplaces)"),
                $"Systemic breakdown modifier humanization failed: exp='{lblExp}', per='{lblPer}', won='{lblWon}', ideo='{lblIdeo}', neo='{lblNeo}', aff='{lblAff}', st='{lblSt}', emb='{lblEmb}'");

            // Verify [L2.3]/[L2.4] TurnPromptAssembler.AppendBreakdownLineIfPresent calls FormatBreakdownModifierLabel (no raw unhumanized dump)
            var pView = BuildBaseEra1View();
            pView.Economy.MoneyBreakdown = new() { new() { Label = "Effect_EmpireBonus_Resource21", Gain = 42f } };
            pView.Settlements[0].FoodBreakdown = new() { new() { Label = "GameEffect_City_Overpopulated", Gain = -16f } };
            var manuals120 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt120, _) = TurnPromptAssembler.Assemble(pView, manuals120);
            Assert(prompt120.Contains("Incense Per-Copy Bonus (Effect_EmpireBonus_Resource21)") &&
                   prompt120.Contains("Overpopulation Penalty (GameEffect_City_Overpopulated)"),
                "TurnPromptAssembler [L2.3]/[L2.4] must route breakdown lines through FormatBreakdownModifierLabel.");

            // (b) CleanMarkup & live AssetBundle descriptions strip [TBD_*] dev tags completely (e.g. Caravanserai [TBD_EXOTIC])
            string cleanedTbd = OfficialEnglishLocalization.CleanMarkup("[TBD_EXOTIC] Armies starting their Turn on the Caravanserai double their movement.");
            string caravDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Extension_Era5_AfsharidPersia", 300) ?? string.Empty;
            Assert(!cleanedTbd.Contains("TBD_EXOTIC") && cleanedTbd.StartsWith("Armies starting their Turn") &&
                   !caravDesc.Contains("TBD_"),
                $"CleanMarkup & live AssetBundle must strip [TBD_*] dev markers. clean='{cleanedTbd}', carav='{caravDesc}'");

            // (c) FormatResourceAccessCountProperty & live AssetBundle classify 01..08 as Strategic (NEVER Luxury!) and 11..34 as Luxury
            string saltProp = OfficialEnglishLocalization.FormatResourceAccessCountProperty("05");
            string incProp = OfficialEnglishLocalization.FormatResourceAccessCountProperty("21");
            string invWorkshopDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Infrastructure_Science_Family01_02", 300) ?? string.Empty;
            Assert(saltProp.Contains("Saltpetre") && saltProp.Contains("Strategic") && !saltProp.Contains("Luxury") &&
                   incProp.Contains("Luxury") && incProp.Contains("Luxury21") &&
                   !invWorkshopDesc.Contains("Luxury Access (Resource05)") &&
                   (string.IsNullOrEmpty(invWorkshopDesc) || invWorkshopDesc.Contains("Strategic05")),
                $"Resource access count classification failed: 05='{saltProp}', 21='{incProp}', invWorkshop='{invWorkshopDesc}'");

            // (d) FormatImmediateCityGainsTag maps all 17+ live T396 SettlementImprovementEvaluator properties cleanly
            string infraGains = EnginePanelInspector.FormatImmediateCityGainsTag(new List<PropertyBreakdownLineDto>
            {
                new() { Label = "PollutionNet", Gain = 8f },
                new() { Label = "MilitiaVeterancyLevel", Gain = 1f },
                new() { Label = "ExperienceGainOnUnitCreation", Gain = 25f },
                new() { Label = "StealthDetection", Gain = 16f },
                new() { Label = "ResourceAccessProduced", Gain = 2f },
                new() { Label = "UnitCombatStrengthBonus", Gain = 10f },
                new() { Label = "AntiAirCombatStrength", Gain = 5f }
            });
            Assert(infraGains.Contains("+8 Pollution/t") &&
                   infraGains.Contains("+1 Militia Veterancy") &&
                   infraGains.Contains("+25 Unit Spawn XP") &&
                   infraGains.Contains("+16 Stealth Detection") &&
                   infraGains.Contains("+2 Resource Access Produced") &&
                   infraGains.Contains("+10 Unit Combat Strength") &&
                   infraGains.Contains("+5 Anti-Air Combat Strength"),
                $"Complete infra gain property mapping failed: {infraGains}");

            // (e) Anti-Cheat & Human-Player UI Parity boundary is explicitly reinforced in System Prompt, send_feedback spec, and Charter
            string sysPrompt = LlmResponseParser.BuildToolCallingSystemPrompt(0, "Ming", 600, 4);
            string fbDesc = TurnToolCatalog.AllSpecs["send_feedback"].ShortDescription;
            string m00 = manuals120.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            Assert(sysPrompt.Contains("Strict Human-Player UI Parity Boundary") &&
                   sysPrompt.Contains("synthetic financial/multi-city/post-queue yield calculators") &&
                   fbDesc.Contains("Strict parity: do NOT request FoW leaks") &&
                   m00.Contains("100% Human-Player UI Parity"),
                "Anti-Cheat Human-Player UI Parity boundary must be explicitly stated in System Prompt, send_feedback spec, and 00_core_rules_charter.md.");
        });

        Run("121. Patrol #85 (#689): Untruncated Infra Pollution Tooltips, Compact [L2.4] EngineGain, Per-City Pollution Breakdown & FoW-Safe Global Polluters", () =>
        {
            // (a) Live AssetBundle official description for Industrial Silos humanizes PollutionNet -> Pollution/t,
            // Districts -> each matching District, and is NEVER truncated at 110 chars ("Districts (F...").
            string silosDesc = OfficialEnglishLocalization.ResolveOfficialDescription("Infrastructure_Food_Family03_03", 240) ?? string.Empty;
            if (!string.IsNullOrEmpty(silosDesc))
            {
                Assert(!silosDesc.Contains("PollutionNet") &&
                       silosDesc.Contains("Pollution/t") &&
                       (silosDesc.Contains("each matching District (Farmers Quarter)") || silosDesc.Contains("each matching District (Food)")) &&
                       !silosDesc.EndsWith("..."),
                    $"Industrial Silos tooltip must humanize PollutionNet & Districts without truncating '(Farmers Quarter)': '{silosDesc}'");
            }

            // (b) FormatQueuedNonMapEffectTag(q, city) surfaces BOTH resolved EngineGain AND untruncated Effect:
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 2;
            v.Economy.PollutionEnabled = true;
            v.Economy.EmpirePollutionStock = 900f;
            v.Economy.EmpirePollutionNet = 20f;
            v.Economy.GlobalPollutionStock = 6945f;
            v.Economy.GlobalPollutionNet = 202.7f;
            v.Economy.GlobalLowPollutionThreshold = 15000f;
            v.Economy.GlobalEndGamePollutionThreshold = 30000f;
            v.Economy.TopPolluterEmpireIndex = 0;
            v.Diplomacy.MajorRelations = new()
            {
                new() { OtherEmpireIndex = 0, OtherEmpireName = "Swedes" }
                // Empire 3 intentionally unmet -> must render as "Unknown Empire" (zero FoW leak!)
            };
            v.Economy.GlobalPollutionParticipants = new List<GlobalPollutionParticipantDto>
            {
                new() { EmpireIndex = 0, PollutionStock = 4200f, PollutionNet = 120f, IsTopPolluter = true },
                new() { EmpireIndex = 2, PollutionStock = 900f, PollutionNet = 20f, IsTopPolluter = false },
                new() { EmpireIndex = 3, PollutionStock = 1845f, PollutionNet = 62.7f, IsTopPolluter = false }
            };

            var city = v.Settlements[0];
            city.Name = "Memphis";
            city.Yields.Industry = 100f;
            city.Yields.Pollution = 20f;
            city.PollutionBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Effect_Infrastructure_Industry_Family01_04", Gain = 14f },
                new() { Label = "Effect_Extension_Base_Airport", Gain = 10f },
                new() { Label = "Effect_Feature_Forest", Gain = -4f }
            };
            city.ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 0, DefinitionName = "Infrastructure_Food_Family03_03", LocalizedName = "Industrial Silos", ProductionCost = 800f, InvestedProduction = 0f, TurnsRemainingEstimate = 8f, TargetTileIndex = -1 },
                new() { QueueIndex = 1, DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", ProductionCost = 400f, InvestedProduction = 0f, TurnsRemainingEstimate = 4f, TargetTileIndex = 10 }
            };
            city.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Infrastructure_Food_Family03_03",
                    LocalizedName = "Industrial Silos",
                    Category = "SettlementImprovement",
                    IsAvailable = true,
                    ProductionCost = 800f,
                    ExactTurnsToBuild = 8,
                    ImmediateCityGainLines = new List<PropertyBreakdownLineDto>
                    {
                        new() { Label = "GrowthNet", Gain = 22f },
                        new() { Label = "PollutionNet", Gain = 8f }
                    }
                }
            };

            string qTag = EnginePanelInspector.FormatQueuedNonMapEffectTag(city.ConstructionQueue[0], city);
            Assert(qTag.Contains("EngineGain=`+22 Food, +8 Pollution/t`") && !qTag.Contains("Districts (F..."),
                $"Queued Infrastructure tag must include resolved EngineGain and untruncated effect: '{qTag}'");

            // (c) [L2.4] Compact Build Summary + City Yields + Pollution Breakdown + Queued Gain all render cleanly
            string compact = EnginePanelInspector.FormatCityCompactBuildSummary(city, v);
            Assert(compact.Contains("Industrial Silos(`Infrastructure_Food_Family03_03`, `est. 8`t, +22 Food, +8 Pollution/t)"),
                $"[L2.4] compact build summary must distinguish the rate estimate and preserve EngineGain: '{compact}'");
            var offer = city.AvailableConstructions.Single();
            offer.NumberOfProductionTurns = offer.ExactTurnsToBuild = 7;
            Assert(EnginePanelInspector.FormatCityCompactBuildSummary(city, v)
                .Contains("Industrial Silos(`Infrastructure_Food_Family03_03`, `UI 7`t, +22 Food, +8 Pollution/t)"),
                "[L2.4] a live quote must supersede the rate estimate without erasing EngineGain.");

            var manuals121 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt121, _) = TurnPromptAssembler.Assemble(v, manuals121);
            string pollLine = prompt121.Split('\n').FirstOrDefault(l => l.Contains("Pollution Breakdown")) ?? "(missing)";
            string airportLbl = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_Extension_Base_Airport");
            Assert(prompt121.Contains("**Pollution=`+20.0/t`**") &&
                   prompt121.Contains("*Pollution Breakdown*:") &&
                   prompt121.Contains("Coal Plant (Effect_Infrastructure_Industry_Family01_04): `+14`") &&
                   prompt121.Contains($"{airportLbl}: `+10`") &&
                   !airportLbl.Equals("Effect_Extension_Base_Airport", StringComparison.OrdinalIgnoreCase) &&
                   prompt121.Contains("Forest (Effect_Feature_Forest): `-4`"),
                $"[L2.4] must surface per-City PollutionNet and humanized per-source Pollution Breakdown. line='{pollLine}', airport='{airportLbl}'");

            // (d) view_panel(tab="cities") surfaces City Pollution, Pollution Breakdown & untruncated Infrastructure tooltip
            string citiesPanel = EnginePanelInspector.InspectPanel(v, "cities", null);
            Assert(citiesPanel.Contains("- **City Pollution**: Net=`+20.0/t`") &&
                   citiesPanel.Contains("- **Pollution Breakdown (Engine Native Modifiers)**:") &&
                   citiesPanel.Contains("Coal Plant (Effect_Infrastructure_Industry_Family01_04): `+14`") &&
                   citiesPanel.Contains("EngineGain=`+22 Food, +8 Pollution/t`"),
                "view_panel(tab=\"cities\") must display City Pollution, per-source Pollution Breakdown, and infra EngineGain.");

            // (e) view_panel(tab="economy") surfaces Empire Pollution by City + FoW-safe Global Polluters
            string econPanel = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(econPanel.Contains("*Empire Pollution by City*: Memphis: `+20.0/t`") &&
                   econPanel.Contains("*Global Polluters (Native Top-Bar Tooltip)*:") &&
                   econPanel.Contains("E0 (Swedes): `4200` (`+120.0/t`) [TopPolluter]") &&
                   econPanel.Contains("E2 (You): `900` (`+20.0/t`)") &&
                   econPanel.Contains("Unknown Empire: `1845` (`+62.7/t`)") &&
                   !econPanel.Contains("E3 ("),
                $"view_panel(tab=\"economy\") must display per-city Empire Pollution and FoW-safe Global Polluters: {econPanel}");
        });

        Run("122. Patrol #86 (#690): Signed Negative PollutionHealingNet Formatting & Deterministic Global Pollution Sink/End-Game Rules", () =>
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 3;
            v.Economy.PollutionEnabled = false; // even if PollutionEnabled flag is false, negative net healing must surface!
            v.Economy.EmpirePollutionStock = 0f;
            v.Economy.EmpirePollutionNet = -6f; // e.g., 2 Nature Reserves (-3/t each) with 0 polluting buildings
            v.Economy.GlobalPollutionStock = 9620f;
            v.Economy.GlobalPollutionNet = -2.5f;
            v.Economy.GlobalLowPollutionThreshold = 15000f;
            v.Economy.GlobalEndGamePollutionThreshold = 30000f;
            v.Economy.TopPolluterEmpireIndex = 0;
            v.Settlements[0].Yields.Pollution = -6f;
            v.Economy.GlobalPollutionParticipants = new List<GlobalPollutionParticipantDto>
            {
                new() { EmpireIndex = 3, PollutionStock = 0f, PollutionNet = -6f, IsTopPolluter = false }
            };

            var manuals122 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt122, _) = TurnPromptAssembler.Assemble(v, manuals122);
            Assert(prompt122.Contains("Pollution: Empire=`-6.0/t` (`0`), Global=`9620/30000` (`-2.5/t`)") &&
                   !prompt122.Contains("+-6.0/t") &&
                   !prompt122.Contains("+-2.5/t"),
                $"[L2.3] must render signed negative PollutionNet cleanly without '+-': {prompt122}");

            string econ122 = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(econ122.Contains("Empire=`0` (`-6.0/t`)") &&
                   econ122.Contains("E3 (You): `0` (`-6.0/t`)") &&
                   econ122.Contains("*Pollution Mechanics*: No passive global decay or separate sink table") &&
                   econ122.Contains("Nature Reserve") &&
                   econ122.Contains("GlobalPollutionStock >= GlobalEndGamePollutionThreshold"),
                $"view_panel(tab=\"economy\") must render negative healing EmpirePollutionNet and Pollution Mechanics note: {econ122}");

            string m00 = manuals122.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            string m02 = manuals122.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(m00.Contains("Nature Reserve") && m00.Contains("PollutionHealingNet") &&
                   m02.Contains("Pollution, Healing Sinks & Global End-Game Trigger") &&
                   m02.Contains("no zero floor") &&
                   m02.Contains("Extension_Base_NaturalReserve"),
                "Manuals 00 and 02 must document deterministic PollutionHealingNet sinks and no-passive-decay GlobalPollutionStock rule.");
        });

        Run("123. Patrol #87 (#691-#692): Multi-Copy ConstructionOnValidTiles Enumeration, NaturalReserve POI_NaturalModifier Rule & freeOnly Overbuild Clarity", () =>
        {
            var v = BuildBaseEra1View();
            int w = v.Meta.WorldWidth;
            var harappa = v.Settlements[0];
            harappa.SettlementGuid = 790;
            harappa.Name = "Harappa";
            harappa.MainTerritoryIndex = 33;
            harappa.AttachedTerritoryIndices = new List<int> { 33, 39 };
            harappa.ConstructionQueue = new List<QueuedConstructionDto>
            {
                new() { QueueIndex = 1, DefinitionName = "Extension_Base_NaturalReserve", LocalizedName = "Nature Reserve", TargetTileIndex = 7 * w + 41, TargetColumn = 41, TargetRow = 7, ProductionCost = 2586f, InvestedProduction = 0f },
                new() { QueueIndex = 2, DefinitionName = "Extension_Base_NaturalReserve", LocalizedName = "Nature Reserve", TargetTileIndex = 9 * w + 41, TargetColumn = 41, TargetRow = 9, ProductionCost = 2586f, InvestedProduction = 0f },
                new() { QueueIndex = 3, DefinitionName = "Extension_Base_NaturalReserve", LocalizedName = "Nature Reserve", TargetTileIndex = 6 * w + 42, TargetColumn = 42, TargetRow = 6, ProductionCost = 2586f, InvestedProduction = 0f }
            };
            harappa.AvailableConstructions = new List<AvailableConstructionDto>
            {
                new()
                {
                    DefinitionName = "Extension_Base_NaturalReserve",
                    LocalizedName = "Nature Reserve",
                    Category = "ExtensionDistrict",
                    IsAvailable = false,
                    FailureFlags = "ConstructionOnValidTiles",
                    ProductionCost = 2586f
                }
            };

            // (a) Preserve all three occupied rows without manufacturing a site count or completion.
            string mapOut = LiveMapDatabase.ExecuteMapCity(v, "790", "Extension_Base_NaturalReserve", compact: true, freeOnly: true);
            Assert(mapOut.Contains("Already Queued (3 copies):") &&
                   mapOut.Contains("[QUEUED #1] (41,7)") &&
                   mapOut.Contains("[QUEUED #2] (41,9)") &&
                   mapOut.Contains("[QUEUED #3] (42,6)") &&
                   mapOut.Contains("New copy unavailable in this menu (`ConstructionOnValidTiles`)") &&
                   mapOut.Contains("Queue #3 | FailureFlags=unknown | Frozen=unknown") &&
                   !mapOut.Contains("0 Additional Valid Placement Hexes Remain") && !mapOut.Contains("will build normally") &&
                   mapOut.Contains("POI_NaturalModifier01..18") &&
                   mapOut.Contains("Unicity=Any") &&
                   !mapOut.Contains("only prevents queueing a duplicate copy"),
                $"Harappa multi-copy ConstructionOnValidTiles preview must list all 3 queued sites and POI_NaturalModifier rule. Got:\n{mapOut}");

            // (b) This fixture supplies a menu flag but no placement evaluation.
            string citiesPanel = EnginePanelInspector.InspectPanel(v, "cities", "790");
            Assert(citiesPanel.Contains("AlreadyQueued#1@(41,7),#2@(41,9),#3@(42,6)") &&
                   citiesPanel.Contains("CatalogFlags=ConstructionOnValidTiles") && !citiesPanel.Contains("0 remaining valid hexes") &&
                   EnginePanelInspector.CanOverbuildDistrictInMapCity("Extension_Base_NaturalReserve"),
                $"view_panel(cities) must enumerate all queued copies and allow overbuildable Nature Reserve. Got:\n{citiesPanel}");

            // (c) Available Nature Reserve with 1 queued + 1 ReplacesBuilt candidate under freeOnly=true clarifies freeOnly=false pointer & 1+1=2 math
            int tQueued = 15 * w + 44;
            int tOverbuild = 16 * w + 44;
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = tQueued, Column = 44, Row = 15, TerritoryIndex = 34, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Ocean" });
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = tOverbuild, Column = 44, Row = 16, TerritoryIndex = 34, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Forest", DistrictName = "Extension_Base_Food" });
            var bibracte = new SettlementCompleteState
            {
                SettlementGuid = 2238,
                Name = "Bibracte",
                Status = "City",
                MainTerritoryIndex = 34,
                AttachedTerritoryIndices = new List<int> { 34 },
                Yields = new FimsDto { Industry = 150f },
                Districts = new List<DistrictCompleteState>
                {
                    new() { DistrictType = "Extension", DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", TileIndex = tOverbuild, Column = 44, Row = 16 }
                },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new() { QueueIndex = 2, DefinitionName = "Extension_Base_NaturalReserve", LocalizedName = "Nature Reserve", TargetTileIndex = tQueued, TargetColumn = 44, TargetRow = 15, ProductionCost = 1197f }
                },
                AvailableConstructions = new List<AvailableConstructionDto>
                {
                    new()
                    {
                        DefinitionName = "Extension_Base_NaturalReserve",
                        LocalizedName = "Nature Reserve",
                        Category = "ExtensionDistrict",
                        IsAvailable = true,
                        ProductionCost = 1197f,
                        ValidPlacementTiles = new List<DistrictPlacementOptionDto>
                        {
                            new() { TileIndex = tOverbuild, Column = 44, Row = 16, TerritoryIndex = 34, HasExactEngineBreakdown = true, SettlementGain = new FimsDto { Influence = 2f } }
                        }
                    }
                }
            };
            v.Settlements.Add(bibracte);
            string bibOut = LiveMapDatabase.ExecuteMapCity(v, "2238", "Extension_Base_NaturalReserve", compact: true, freeOnly: true);
            Assert(bibOut.Contains("TotalInclQueuedSameType=`2`") &&
                   bibOut.Contains("freeOnly=false") &&
                   bibOut.Contains("`1` additional + `1` queued = `2` total") &&
                   bibOut.Contains("POI_NaturalModifier01..18"),
                $"Bibracte freeOnly=true preview must explain ReplacesBuilt hiding and 1+1=2 total. Got:\n{bibOut}");

            // (d) Manual Ch.02 documents Nature Reserve POI_NaturalModifier01..18 & ConstructionOnValidTiles
            var manuals123 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string m02 = manuals123.ReadChapter("02")?.MarkdownContent ?? string.Empty;
            Assert(m02.Contains("POI_NaturalModifier01..18") && m02.Contains("ConstructionOnValidTiles"),
                "Manual Ch.02 must document Nature Reserve POI_NaturalModifier01..18 and ConstructionOnValidTiles.");
        });

        Run("124. Patrol #88 (#693): Per-Settlement Influence Yield & Breakdown in [L2.4]/Cities/Economy Panels + Explored POI NaturalSite on map_hex", () =>
        {
            var v = BuildBaseEra1View();
            int w = v.Meta.WorldWidth;
            var city = v.Settlements[0];
            city.Name = "Harappa";
            city.Yields.Influence = 214.5f;
            city.InfluenceBreakdown = new List<PropertyBreakdownLineDto>
            {
                new() { Label = "Territory & Population", Gain = 144f },
                new() { Label = "Effect_Status_City_RepeatableCulture", Gain = 28.8f },
                new() { Label = "Extension_Base_PublicOrder", Gain = 41.7f }
            };

            // (a) [L2.4] surfaces per-City Inf=+214.5 and humanized Influence Breakdown (including Festival RepeatableCulture)
            var manuals124 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (prompt124, _) = TurnPromptAssembler.Assemble(v, manuals124);
            string festLbl = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_Status_City_RepeatableCulture");
            Assert(prompt124.Contains("**Inf=`+214.5`**") &&
                   prompt124.Contains("*Influence Breakdown*:") &&
                   prompt124.Contains("Territory & Population: `+144`") &&
                   prompt124.Contains($"{festLbl}: `+28.8`") &&
                   !festLbl.Equals("Effect_Status_City_RepeatableCulture", StringComparison.OrdinalIgnoreCase),
                $"[L2.4] must surface per-City Influence & humanized Influence Breakdown (fest='{festLbl}').");

            // (b) view_panel(tab="cities") surfaces | Inf=`+214.5/t` & Influence Breakdown
            string citiesPanel = EnginePanelInspector.InspectPanel(v, "cities", null);
            Assert(citiesPanel.Contains("| Inf=`+214.5/t`") &&
                   citiesPanel.Contains("- **Influence Breakdown (Engine Native Modifiers)**:") &&
                   citiesPanel.Contains($"{festLbl}: `+28.8`"),
                $"view_panel(tab=\"cities\") must display per-City Inf and Influence Breakdown.");

            // (c) view_panel(tab="economy") reconciles Empire Influence by Settlement
            string econPanel = EnginePanelInspector.InspectPanel(v, "economy", null);
            Assert(econPanel.Contains("*Empire Influence by Settlement*: Harappa: `+214.5/t`"),
                $"view_panel(tab=\"economy\") must display Empire Influence by Settlement.");

            // (d) map_hex surfaces explored POI NaturalSite (e.g. Coral Reef POI_NaturalModifier08)
            v.Map.ExploredHexTiles.Add(new HexTileCompleteState
            {
                TileIndex = 6 * w + 42,
                Column = 42,
                Row = 6,
                TerritoryIndex = 39,
                VisibilityState = "LiveVisible",
                TerrainType = "TerrainType_Ocean",
                LandmarkName = "POI_NaturalModifier08",
                BaseFims = new FimsDto { Food = 2, Money = 2 }
            });
            string hexOut = LiveMapDatabase.ExecuteMapHex(v, 42, 6, null, null, radius: 1);
            Assert(hexOut.Contains("NaturalSite:") && hexOut.Contains("POI_NaturalModifier08"),
                $"map_hex must render explored POI NaturalSite label: {hexOut}");
        });

        Run("125. Patrol #89 (#694): city_queue requires explicit removal before reusing a queued hex", () =>
        {
            var v = BuildBaseEra1View();
            int w = v.Meta.WorldWidth;
            int tSwap = 13 * w + 67;
            int tWater = 14 * w + 67;
            var hexMap = new Dictionary<int, HexTileCompleteState>
            {
                [tSwap] = new() { TileIndex = tSwap, Column = 67, Row = 13, TerritoryIndex = 43, IsWater = false, VisibilityState = "LiveVisible", TerrainType = "TerrainType_Grassland" },
                [tWater] = new() { TileIndex = tWater, Column = 67, Row = 14, TerritoryIndex = 43, IsWater = true, VisibilityState = "LiveVisible", TerrainType = "TerrainType_CoastalWater" }
            };
            var babylon = v.Settlements[0];
            babylon.Name = "Babylon";
            babylon.Districts = new List<DistrictCompleteState>
            {
                new() { DistrictType = "Extension", DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", TileIndex = tSwap, Column = 67, Row = 13 }
            };
            var qFeast = new QueuedConstructionDto { QueueIndex = 0, DefinitionName = "Repeatable_Food", LocalizedName = "Feast", TargetTileIndex = -1, ProductionCost = 3375f, InvestedProduction = 208f };
            var qFood = new QueuedConstructionDto { QueueIndex = 1, DefinitionName = "Extension_Base_Food", LocalizedName = "Farmers Quarter", TargetTileIndex = tSwap, TargetColumn = 67, TargetRow = 13, ProductionCost = 2887f, InvestedProduction = 0f };
            var qHarbor = new QueuedConstructionDto { QueueIndex = 2, DefinitionName = "Extension_Base_Harbour", LocalizedName = "Harbor", TargetTileIndex = tWater, TargetColumn = 67, TargetRow = 14, ProductionCost = 2887f, InvestedProduction = 0f };
            qFeast.ConstructionId=101; qFood.ConstructionId=102; qHarbor.ConstructionId=103;
            babylon.ConstructionQueue = new List<QueuedConstructionDto> { qFeast, qFood, qHarbor };

            var acMoney = new AvailableConstructionDto { DefinitionName = "Extension_Base_Money", LocalizedName = "Market Quarter", Category = "ExtensionDistrict", IsAvailable = true };
            var acMilitary = new AvailableConstructionDto { DefinitionName = "Extension_Base_Military", LocalizedName = "Garrison", Category = "ExtensionDistrict", IsAvailable = true };
            var acNatProj = new AvailableConstructionDto { DefinitionName = "Extension_NationalProject_SpaceRace_Level1", LocalizedName = "Satellite Launch", Category = "NationalProject", IsAvailable = true };

            babylon.AvailableConstructions = [acMoney, acMilitary, acNatProj];
            v.Map.ExploredHexTiles=hexMap.Values.ToList();
            acMoney.IsPositionable=acMilitary.IsPositionable=true;
            acNatProj.IsEmpireWideConstruction=true;
            void Reject(string name,string row,string code) => RejectQueueInput(v,false,new()
                { ["op"]="add",["cityId"]="791",["item"]=name,["x"]="67",["y"]=row },code);
            Reject(acMoney.DefinitionName,"13","DuplicateQueuedHex");
            Reject(acMoney.DefinitionName,"14","DuplicateQueuedHex");
            Reject(acMilitary.DefinitionName,"13","SameDistrictAlreadyBuilt");
            Reject(acNatProj.DefinitionName,"13","InvalidArguments");
            RejectQueueInput(v,false,new() { ["op"]="replace",["cityId"]="791",
                ["items"]="[{\"item\":\"Extension_Base_Money\",\"x\":67,\"y\":13}]" });
            var remove=EditableQueueToolHandler.MakeQueuePlan(v,"remove",new()
                { ["op"]="remove",["cityId"]="791",["index"]="1" },false).Orders.Single();
            Assert(remove.ActionType=="remove_construction" && remove.Parameters["constructionIndex"]=="1" &&
                qFeast.InvestedProduction==208 && babylon.ConstructionQueue.Count==3,
                "Only the explicit removal may be sent. Keep the observed queue untouched until refresh.");
        });

        Run("126. Parallel Multi-Tool Batching: parallel_tool_calls Payload + 400-Fallback, Contiguous Read-Only Task.WhenAll Partitioning, Thread-Safe Hydration & Neutral Protocol Docs", () =>
        {
            // (a) OpenAiStreamingClient payload emits parallel_tool_calls:true when tools exist & profile enabled, omits when disabled, and detects HTTP 400/422 rejection cleanly
            var profOn = new LlmEndpointProfile { Model = "deepseek-v4.1-flash-1017", ParallelToolCalls = true };
            var profOff = new LlmEndpointProfile { Model = "deepseek-v4.1-flash-1017", ParallelToolCalls = false };
            var dummyMsgs = new List<LlmChatMessage> { new() { Role = "user", Content = "hi" } };
            var dummyTools = new List<object> { new { type = "function", function = new { name = "view_panel" } } };

            string payloadOn = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profOn, dummyMsgs, false, dummyTools, "auto", includeParallelToolCalls: true);
            string payloadFallback = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profOn, dummyMsgs, false, dummyTools, "auto", includeParallelToolCalls: false);
            string payloadProfOff = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profOff, dummyMsgs, false, dummyTools, "auto", includeParallelToolCalls: true);
            string payloadNoTools = OpenAiStreamingClient.BuildChatCompletionsPayloadJson(profOn, dummyMsgs, false, null, "auto", includeParallelToolCalls: true);

            Assert(payloadOn.Contains("\"parallel_tool_calls\":true") &&
                   !payloadFallback.Contains("parallel_tool_calls") &&
                   payloadProfOff.Contains("\"parallel_tool_calls\":false") &&
                   !payloadNoTools.Contains("parallel_tool_calls") &&
                   OpenAiStreamingClient.IsParallelToolCallsRejection(400, "{\"error\":{\"message\":\"unknown field parallel_tool_calls\"}}") &&
                   OpenAiStreamingClient.IsParallelToolCallsRejection(422, "parallel_tool_calls not supported") &&
                   !OpenAiStreamingClient.IsParallelToolCallsRejection(400, "invalid model") &&
                   !OpenAiStreamingClient.IsParallelToolCallsRejection(500, "parallel_tool_calls"),
                $"OpenAiStreamingClient parallel_tool_calls payload or rejection check failed: on={payloadOn}");

            // (b) Contiguous pure read-only batching preserves exact causal order around writes & disk-writing meta tools (save_notes / send_feedback stay sequential!)
            var mixedCalls = new List<LlmToolCall>
            {
                new() { Id = "c1", Name = "map_city" },
                new() { Id = "c2", Name = "map_city" },
                new() { Id = "c3", Name = "view_panel" },
                new() { Id = "c4", Name = "city_queue" },
                new() { Id = "c5", Name = "city_buyout" },
                new() { Id = "c6", Name = "map_hex" },
                new() { Id = "c7", Name = "map_route" },
                new() { Id = "c8", Name = "save_notes" },
                new() { Id = "c9", Name = "send_feedback" }
            };
            var groups = EmpireTurnToolSession.PartitionNonTerminalCallsIntoExecutionGroups(mixedCalls);
            Assert(groups.Count == 6 &&
                   groups[0].IsParallelReadOnlyBatch && groups[0].Calls.Count == 3 &&
                   !groups[1].IsParallelReadOnlyBatch && groups[1].Calls[0].Name == "city_queue" &&
                   !groups[2].IsParallelReadOnlyBatch && groups[2].Calls[0].Name == "city_buyout" &&
                   groups[3].IsParallelReadOnlyBatch && groups[3].Calls.Count == 2 &&
                   !groups[4].IsParallelReadOnlyBatch && groups[4].Calls[0].Name == "save_notes" &&
                   !groups[5].IsParallelReadOnlyBatch && groups[5].Calls[0].Name == "send_feedback",
                $"PartitionNonTerminalCallsIntoExecutionGroups failed: count={groups.Count}");

            // Single isolated read-only call stays non-parallel (no unnecessary Task.WhenAll overhead)
            var singleRo = EmpireTurnToolSession.PartitionNonTerminalCallsIntoExecutionGroups(new List<LlmToolCall> { new() { Id = "s1", Name = "view_panel" } });
            Assert(singleRo.Count == 1 && !singleRo[0].IsParallelReadOnlyBatch,
                "Single read-only call should not create a parallel batch.");

            // (c) Concurrent ApplyLivePlacementPreviewTiles stress test on the same AvailableConstructionDto (lock(ac) thread safety)
            var sharedAc = new AvailableConstructionDto { DefinitionName = "Extension_Base_Food", Category = "ExtensionDistrict", IsAvailable = true };
            var stressTasks = Enumerable.Range(0, 16).Select(i => Task.Run(() =>
            {
                var fresh = new List<DistrictPlacementOptionDto>
                {
                    new() { TileIndex = 100, Column = 20, Row = 1, HasExactEngineBreakdown = true },
                    new() { TileIndex = 100, Column = 20, Row = 1, HasExactEngineBreakdown = true },
                    new() { TileIndex = 101 + (i % 3), Column = 21, Row = 1, HasExactEngineBreakdown = true }
                };
                InspectionAndMetaToolHandler.ApplyLivePlacementPreviewTiles(sharedAc, fresh);
            })).ToArray();
            Task.WaitAll(stressTasks);
            Assert(sharedAc.ValidPlacementTiles != null && sharedAc.ValidPlacementTiles.Count == 2 &&
                   sharedAc.ValidPlacementTiles.All(t => t.HasExactEngineBreakdown),
                "Concurrent ApplyLivePlacementPreviewTiles must be thread-safe and deduplicated.");

            // (d) Neutral System Prompt & Charter document Multi-Tool Parallel Batching Protocol cleanly
            string sysPrompt = LlmResponseParser.BuildToolCallingSystemPrompt(0, "Ming", 600, 4);
            var manuals126 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            string m00 = manuals126.ReadChapter("00")?.MarkdownContent ?? string.Empty;
            Assert(sysPrompt.Contains("Multi-Tool Parallel Batching Protocol") &&
                   sysPrompt.Contains("ActionErrorInSameRound") &&
                   sysPrompt.Contains("save_notes") &&
                   m00.Contains("Multi-Tool Batching") &&
                   m00.Contains("save_notes` + `end_turn"),
                "System Prompt and Charter must document neutral Multi-Tool Parallel Batching Protocol.");
        });

        Run("127. Same-Turn Mandatory Wake-Up vs Multi-Turn Deferrable Parity (Vanilla HUMANKIND ReadyForTurnFinishCompletion Rules)", () =>
        {
            // (a) Category B (Multi-Turn Deferrable) items MUST NEVER trigger same-turn wake-up or block end_turn,
            //     AND MUST surface cleanly in EvaluateMultiTurnDeferrableNotices & [L2.1] for next-turn decisions.
            var deferView = BuildBaseEra1View();
            deferView.Meta.Turn = 120;
            deferView.Meta.BridgeVersion = "0.5.13";
            // Satisfy soft idle gates (city queue & research queue non-empty)
            deferView.Settlements[0].ConstructionQueue.Add(new QueuedConstructionDto { DefinitionName = "Extension_Base_Food" });
            deferView.Technology.Queue.Add(new QueuedTechnologyDto { QueueIndex = 0, DefinitionName = "Technology_Era1_01" });
            // Add normal (non-enforced) incoming Demand, Active Grievance, Outbound Agreement Proposal,
            // Loser waiting on Winner for Voluntary Surrender, International Congress Civic & Crisis Votes,
            // Passive Siege, and Paused WaitingSandboxTurnBegin Battle!
            deferView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Zhou",
                DiplomaticState = "Peace",
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Economical",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 0,
                    SignerEmpireIndex = 1 // Outbound! Waiting on E1, NOT blocking E0
                }
            });
            deferView.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 0,
                InitiatorEmpireIndex = 1,
                TargetEmpireIndex = 0,
                GrievanceType = "BorderFriction",
                Status = "Valid"
            });
            deferView.Diplomacy.Grievances.Add(new GrievanceDto
            {
                Index = 0,
                AggrievedEmpireIndex = 1,
                OffenderEmpireIndex = 0,
                GrievanceType = "Trespassing",
                Status = "Active",
                RemainingTurns = 8
            });
            deferView.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
            {
                PoolAllocationIndex = 0,
                WinnerEmpireIndex = 1,
                LoserEmpireIndex = 0, // Self is Loser waiting on Winner E1's answer to voluntary surrender!
                Status = "Proposed",
                IsForced = false,
                WinnerWarScore = 80f
            });
            deferView.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                IsCivicVoteUnlocked = true,
                IsCrisisVoteUnlocked = true,
                AnyActiveCivicVote = true,
                ActiveCivicVote = new InternationalCivicVoteDto { CivicName = "Civics_Army01", TurnEnd = 125, MyChoiceIndex = -1 },
                ActiveCrisisVotes = new List<InternationalCrisisVoteDto>
                {
                    new() { PoolAllocationIndex = 2, DeclaratorEmpireIndex = 1, TargetedEmpireIndex = 2, TurnEnd = 124, MySidedEmpireIndex = -1 }
                }
            };
            deferView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9101UL,
                BattleState = "Siege",
                AttackerEmpireIndex = 1,
                DefenderEmpireIndex = 0,
                IsFinished = false
            });
            deferView.Military.ActiveBattles.Add(new BattleCompleteState
            {
                BattleGuid = 9102UL,
                BattleState = "WaitingSandboxTurnBegin",
                AttackerEmpireIndex = 0,
                DefenderEmpireIndex = 1,
                IsFinished = false
            });

            var deferWakeItems = MandatoryDecisionService.EvaluateSameTurnWakeUpItems(deferView);
            var deferGate = MandatoryDecisionService.EvaluateEndTurnGate(deferView, 1, "Deferrable turn end");
            var deferNotices = MandatoryDecisionService.EvaluateMultiTurnDeferrableNotices(deferView);
            var manuals127 = new ManualRepository(Path.Combine(TestProjectRoot, "manuals"));
            var (deferPrompt, _) = TurnPromptAssembler.Assemble(deferView, manuals127, null, null, 600);

            Assert(deferWakeItems.Count == 0 &&
                   !MandatoryDecisionService.HasUnresolvedHardEngineLocks(deferView) &&
                   string.IsNullOrEmpty(MandatoryDecisionService.BuildSameTurnWakeUpSignature(deferView)) &&
                   deferGate.AllowedToEndTurn,
                $"Multi-turn deferrable items must NEVER trigger same-turn wake-up or block end_turn! WakeItems={deferWakeItems.Count}");
            Assert(deferNotices.Count == 5 &&
                   deferPrompt.Contains("[PENDING / MULTI-TURN — Does NOT block `end_turn`]") &&
                   deferPrompt.Contains("BorderFriction") &&
                   deferPrompt.Contains("Civics_Army01") &&
                   deferPrompt.Contains("crisisId=2") &&
                   deferPrompt.Contains("Passive Siege") &&
                   deferPrompt.Contains("WaitingSandboxTurnBegin"),
                $"Multi-turn deferrable notices must surface cleanly in [L2.1]! Count={deferNotices.Count}");

            // (b) Category A (Vanilla HUMANKIND Same-Turn Engine-Mandatory) items MUST trigger EvaluateSameTurnWakeUpItems,
            //     mount required tools dynamically, block end_turn even with ignoreSoftGates=true, and change signature on Proposed->Countered.
            var wakeView = BuildBaseEra1View();
            wakeView.Meta.Turn = 120;
            wakeView.Meta.BridgeVersion = "0.5.13";
            wakeView.Economy.MoneyStock = 50f;
            // Empty queues -> soft gates present, which MUST be ignored during wake-up (ignoreSoftGates: true)!
            wakeView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 1,
                OtherEmpireName = "Zhou",
                DiplomaticState = "Peace",
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Economical",
                    Status = "Countered",
                    InitiatorEmpireIndex = 0,
                    SignerEmpireIndex = 0, // E1 countered E0's proposal -> flipped back to E0!
                    Bribe = 300f
                },
                PendingConsulateProposition = new ConsulatePropositionDto
                {
                    AgreementType = "ReduceKnownTechCost",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 1,
                    SignerEmpireIndex = 0
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "SignAgreement", IsAvailable = false, CanAfford = false, FailureFlags = "CannotAffordMoneyCost" },
                    new() { Action = "IgnoreAgreement", IsAvailable = true, CanAfford = true }
                }
            });
            // Unaffordable Countered Treaty with E2 (SignTreaty unavailable, ONLY IgnoreTreaty available!)
            wakeView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Khmer",
                DiplomaticState = "War",
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "SignTreaty", IsAvailable = false, CanAfford = false, FailureFlags = "CannotAffordMoneyCost" },
                    new() { Action = "IgnoreTreaty", IsAvailable = true, CanAfford = true }
                }
            });
            // Incoming Gift from E1
            wakeView.Diplomacy.PendingGifts.Add(new GiftPropositionDto
            {
                GiftPropositionIndex = 4,
                InitiatorEmpireIndex = 1,
                OtherEmpireIndex = 0,
                Status = "Proposed",
                IsInitiator = false,
                MoneyCurrent = 250f
            });
            // Voluntary Surrender offered by E2 (Self E0 is Winner!)
            wakeView.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
            {
                PoolAllocationIndex = 7,
                WinnerEmpireIndex = 0,
                LoserEmpireIndex = 2,
                Status = "Proposed",
                IsForced = false,
                WinnerWarScore = 95f
            });
            // Leverage-Enforced Demand from E1
            wakeView.Meta.MandatoryTurnBlockers.Add(new MandatoryBlockerDto
            {
                Category = "EnforcedDemand",
                ReferenceId = "1",
                Description = "Pending enforced demand"
            });

            var wakeItems = MandatoryDecisionService.EvaluateSameTurnWakeUpItems(wakeView);
            Assert(wakeItems.Any(x => x.Category == "DiplomaticProposal" && x.ReferenceId == "1:Agreement:Countered") &&
                   wakeItems.Any(x => x.Category == "DiplomaticProposal" && x.ReferenceId == "2:Treaty:Countered") &&
                   wakeItems.Any(x => x.Category == "ConsulateProposal" && x.ReferenceId.Contains("ReduceKnownTechCost")) &&
                   wakeItems.Any(x => x.Category == "DiplomaticGift" && x.ReferenceId == $"E1->E0@T{wakeView.Diplomacy.PendingGifts[0].ProposedAtTurn}") &&
                   wakeItems.Any(x => x.Category == "SurrenderProposal" && x.ReferenceId == "2:Voluntary:Proposed") &&
                   wakeItems.Any(x => x.Category == "EnforcedDemand" && x.ReferenceId == "1"),
                $"All 6 vanilla same-turn diplomatic blockers must trigger wake-up! Found: {string.Join(", ", wakeItems.Select(x => $"{x.Category}:{x.ReferenceId}"))}");

            var dipAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("diplomacy", wakeView);
            var consAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("consulate_action", wakeView);
            var surAvail = ActionAvailabilityEvaluator.EvaluateToolAvailability("surrender_terms", wakeView);
            Assert(dipAvail.IsAvailable && consAvail.IsAvailable && surAvail.IsAvailable,
                $"Dynamic palette must mount diplomacy/consulate_action/surrender_terms on wake-up: dip={dipAvail.IsAvailable}, cons={consAvail.IsAvailable}, sur={surAvail.IsAvailable}");

            // Signature change verification (Proposed -> Countered changes signature so Wave 2 wakes counterparty)
            string sigCountered = MandatoryDecisionService.BuildSameTurnWakeUpSignature(wakeView);
            wakeView.Diplomacy.MajorRelations[0].PendingAgreementProposition!.Status = "Proposed";
            string sigProposed = MandatoryDecisionService.BuildSameTurnWakeUpSignature(wakeView);
            Assert(!string.Equals(sigCountered, sigProposed, StringComparison.OrdinalIgnoreCase),
                "Wake-up signature must distinguish Proposed vs Countered so chained counter-proposals wake the counterparty.");

            var held = MandatoryDecisionService.EvaluateEndTurnGate(wakeView, 100, "pending", ignoreSoftGates:true);
            Assert(!held.AllowedToEndTurn && held.BlockingItems.Count >= 6 &&
                   MandatoryDecisionService.BuildSameTurnWakeUpSignature(wakeView) == sigProposed,
                "All six diplomatic choices stay pending until the model answers them.");

            // (c) Wake-up end_turn gate ignores soft idle-queue gates once hard locks are cleared
            var softOnlyView = BuildBaseEra1View();
            softOnlyView.Settlements[0].ConstructionQueue.Clear();
            softOnlyView.Technology.Queue.Clear();
            var mainGate = MandatoryDecisionService.EvaluateEndTurnGate(softOnlyView, 1, "Main turn", ignoreSoftGates: false);
            var wakeGate = MandatoryDecisionService.EvaluateEndTurnGate(softOnlyView, 1, "Wake-up response", ignoreSoftGates: true);
            Assert(mainGate.AllowedToEndTurn && wakeGate.AllowedToEndTurn && !wakeGate.DegradedSoftGatePass,
                "Empty queues are optional in both main and wake-up phases.");

            // (d) Effective wake-up wave cap honors backward-compatible config (MaxSubPhasesPerTurn=2 still gets 3 waves; <=1 disables)
            Assert(ArenaMatchRunner.ComputeEffectiveWakeUpWaveCap(new ArenaMatchConfig { MaxSubPhasesPerTurn = 2, MaxSameTurnWakeUpWaves = 3 }) == 3 &&
                   ArenaMatchRunner.ComputeEffectiveWakeUpWaveCap(new ArenaMatchConfig { MaxSubPhasesPerTurn = 1, MaxSameTurnWakeUpWaves = 3 }) == 0 &&
                   MandatoryDecisionService.BuildSameTurnWakeUpBanner(120, 1, wakeItems).Contains("SAME-TURN MANDATORY WAKE-UP"),
                "Wake-up wave cap and banner formatting failed.");
        });
    }
}
