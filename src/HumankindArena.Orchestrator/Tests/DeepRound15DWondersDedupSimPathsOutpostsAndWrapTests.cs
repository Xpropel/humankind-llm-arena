using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static class DeepRound15DWondersDedupSimPathsOutpostsAndWrapTests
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

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 420) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.17",
                GameId = "game-r15d",
                LoadId = "load-r15d",
                SandboxFrame = 4200,
                Turn = turn,
                WorldWidth = 76,
                WorldHeight = 43,
                WorldWrap = true,
                EmpireIndex = seat,
                EmpireName = "Assyrians",
                NumberOfMajorEmpires = 4,
                IsAlive = true
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = 6,
                CurrentFactionName = "Civilization_Era6_Americans",
                CurrentFactionLocalizedName = "Americans",
                AffinityOrientation = "Expansionist",
                EraStarsEarned = 14,
                EraStarsRequired = 0,
                IsNextEraUnlocked = false
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 12000f,
                MoneyStockExact = 12000m,
                InfluenceStock = 4000f,
                InfluenceStockExact = 4000m,
                CityCap = 10,
                CityCountingTowardCap = 1
            },
            Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 818UL,
                    Name = "Assur",
                    Status = "City",
                    IsCapital = true,
                    IsAbleToProduce = true,
                    Column = 20,
                    Row = 15,
                    MainTerritoryIndex = 3,
                    AttachedTerritoryIndices = new List<int> { 3 },
                    Population = 24f,
                    PopulationLimit = 30f,
                    GrowthStock = 40f,
                    GrowthLimit = 100f,
                    GrowthNet = 12f,
                    FoodProduced = 70f,
                    PopulationConsumption = 58f,
                    StabilityCurrent = 92f,
                    StabilityTarget = 92f,
                    CurrentPublicOrderState = "Jubilation",
                    TargetPublicOrderState = "Jubilation",
                    Yields = new FimsDto { Food = 70f, Industry = 450f, Money = 220f, Science = 380f },
                    Workplaces = new List<WorkplaceSlotDto>
                    {
                        new() { WorkplaceType = "Food", AssignedPopulation = 6f, MaxSlots = 8f, GainPerPopulation = 10f },
                        new() { WorkplaceType = "Industry", AssignedPopulation = 8f, MaxSlots = 8f, GainPerPopulation = 10f },
                        new() { WorkplaceType = "Money", AssignedPopulation = 5f, MaxSlots = 7f, GainPerPopulation = 10f },
                        new() { WorkplaceType = "Science", AssignedPopulation = 5f, MaxSlots = 7f, GainPerPopulation = 10f }
                    }
                }
            },
            WondersAndProjects = new WondersAndProjectsState
            {
                ClaimInfluenceExact = 1000m,
                WonderClaimInfluenceThreshold = 1000f,
                CompetitiveDeedsObserved = true,
                CompetitiveDeedsEnabled = true
            }
        };

    private static List<CompetitiveDeedDto> BuildSyntheticDeeds(int openCount, int groupedOpenCount, int claimedByYouCount, int claimedByOthersCount, int seat = 0)
    {
        var deeds = new List<CompetitiveDeedDto>(openCount + groupedOpenCount + claimedByYouCount + claimedByOthersCount);
        int idx = 1;
        for (int i = 0; i < openCount; i++, idx++)
        {
            deeds.Add(new CompetitiveDeedDto
            {
                ViewerEmpireIndex = seat,
                DefinitionName = $"Fame_CompetitiveDeed_Synthetic_{idx:D2}",
                LocalizedName = $"Synthetic Deed #{idx:D2}",
                DeedType = "Common",
                IsSpecified = true,
                CanBeWonByViewer = true,
                WonByViewer = false,
                FameReward = 100f,
                FameRewardExact = 100m
            });
        }
        for (int i = 0; i < groupedOpenCount; i++, idx++)
        {
            deeds.Add(new CompetitiveDeedDto
            {
                ViewerEmpireIndex = seat,
                DefinitionName = $"Fame_CompetitiveDeed_Grouped_{idx:D2}",
                LocalizedName = $"Grouped Deed #{idx:D2}",
                DeedType = "PerNaturalWonder",
                IsSpecified = false,
                GroupedUntilWon = true,
                CanBeWonByViewer = true,
                WonByViewer = false,
                FameReward = 100f,
                FameRewardExact = 100m
            });
        }
        for (int i = 0; i < claimedByYouCount; i++, idx++)
        {
            deeds.Add(new CompetitiveDeedDto
            {
                ViewerEmpireIndex = seat,
                DefinitionName = $"Fame_CompetitiveDeed_Synthetic_{idx:D2}",
                LocalizedName = $"Synthetic Deed #{idx:D2}",
                DeedType = "Common",
                IsSpecified = true,
                CanBeWonByViewer = false,
                WonByViewer = true,
                ViewerWinningTurn = 200 + i,
                WinningEmpireIndices = new List<int?> { seat },
                FameReward = 100f,
                FameRewardExact = 100m
            });
        }
        for (int i = 0; i < claimedByOthersCount; i++, idx++)
        {
            deeds.Add(new CompetitiveDeedDto
            {
                ViewerEmpireIndex = seat,
                DefinitionName = $"Fame_CompetitiveDeed_Synthetic_{idx:D2}",
                LocalizedName = $"Synthetic Deed #{idx:D2}",
                DeedType = "Common",
                IsSpecified = true,
                CanBeWonByViewer = false,
                WonByViewer = false,
                WinningEmpireIndices = new List<int?> { (seat + 1) % 4 },
                FameReward = 100f,
                FameRewardExact = 100m
            });
        }
        return deeds;
    }

    public static void Run(ref int passed, ref int failed)
    {
        int localPassed = 0;
        int localFailed = 0;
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
        passed += localPassed;
        failed += localFailed;
    }

    public static void Run(Action<string, Action> runTest)
    {
        runTest("DeepR15D-1: tab=\"wonders\" collapses >4 Competitive Fame Deeds into a compact summary pointing to view_panel(tab=\"deeds\") while keeping <=4 inline and tab=\"deeds\" full", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 420);
            view.WondersAndProjects.ArtificialWonders.Add(new ArtificialWonderDto
            {
                DefinitionName = "Extension_ArtificialWonder_Era1_PyramidsOfGiza",
                LocalizedName = "Pyramids of Giza",
                EraIndex = 1,
                Status = "Built",
                IsBuilt = true,
                ClaimedByEmpireIndex = 0,
                IsClaimedByViewer = true,
                FameOnFirstCompletion = 100f
            });
            // Live-scale 28 deeds: 8 specified open + 2 grouped open = 10 open, 7 claimed by viewer, 11 claimed by others.
            view.WondersAndProjects.CompetitiveDeeds = BuildSyntheticDeeds(openCount: 8, groupedOpenCount: 2, claimedByYouCount: 7, claimedByOthersCount: 11, seat: 0);

            string wonders28 = EnginePanelInspector.InspectPanel(view, "wonders", null);
            string deeds28 = EnginePanelInspector.InspectPanel(view, "deeds", null);

            Assert(wonders28.Contains("### Competitive Fame Deeds (Summary)", StringComparison.Ordinal) &&
                   wonders28.Contains("Total=`28` deeds: Open to you=`10`, Claimed=`7`, Claimed by others=`11`.", StringComparison.Ordinal) &&
                   wonders28.Contains("Call view_panel(tab=\"deeds\") for the full 28-deed list, targets, and Fame rewards.", StringComparison.Ordinal) &&
                   !wonders28.Contains("Synthetic Deed #01", StringComparison.Ordinal) &&
                   !wonders28.Contains("Synthetic Deed #28", StringComparison.Ordinal),
                $"wonders with 28 deeds must emit compact summary pointing to tab=\"deeds\" without dumping all 28 rows:\n{wonders28}");

            Assert(deeds28.Contains("## Competitive Fame Deeds", StringComparison.Ordinal) &&
                   !deeds28.Contains("### Competitive Fame Deeds (Summary)", StringComparison.Ordinal) &&
                   deeds28.Contains("Synthetic Deed #01", StringComparison.Ordinal) &&
                   deeds28.Contains("Synthetic Deed #28", StringComparison.Ordinal) &&
                   wonders28.Length < deeds28.Length,
                $"tab=\"deeds\" must keep the full 28-deed list intact:\n{deeds28}");

            // Boundary check: <=4 deeds stays inline so all legacy patrol fixtures remain untouched!
            view.WondersAndProjects.CompetitiveDeeds = BuildSyntheticDeeds(openCount: 2, groupedOpenCount: 0, claimedByYouCount: 1, claimedByOthersCount: 1, seat: 0);
            string wonders4 = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wonders4.Contains("### Competitive Fame Deeds", StringComparison.Ordinal) &&
                   !wonders4.Contains("### Competitive Fame Deeds (Summary)", StringComparison.Ordinal) &&
                   wonders4.Contains("Synthetic Deed #01", StringComparison.Ordinal) &&
                   wonders4.Contains("Synthetic Deed #04", StringComparison.Ordinal),
                $"wonders with <=4 deeds must preserve full inline Competitive Fame Deeds section:\n{wonders4}");

            // 1-deed fixture also stays inline
            view.WondersAndProjects.CompetitiveDeeds = BuildSyntheticDeeds(openCount: 1, groupedOpenCount: 0, claimedByYouCount: 0, claimedByOthersCount: 0, seat: 0);
            string wonders1 = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wonders1.Contains("Synthetic Deed #01", StringComparison.Ordinal) &&
                   !wonders1.Contains("(Summary)", StringComparison.Ordinal),
                $"wonders with 1 deed must stay inline:\n{wonders1}");
        });

        runTest("DeepR15D-2: EffectHumanizer humanizes wonder/religion sim paths, unit/diocese/city-flag tags, properties, and Endgame/SatelliteCity breakdown labels cleanly without breaking DeepR9C-1 or DeepR10B-6", () =>
        {
            var emptyEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var sampleEn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["%Tag_Diocese_StateReligion"] = "Official State Faith",
                ["%Effect_EmpireBonus_EndGame_PsychicPowersTitle"] = "Psionic Supremacy",
                ["%Effect_EmpireBonus_SatelliteCityBonuses3Title"] = "Orbital City Bonus"
            };

            // (a) Sim Paths (including dynamic Settlement/Empire/Religion/, Settlement/Empire/, Settlement/ stripping)
            Assert(OfficialEnglishLocalization.HumanizeSimPath(new[] { "Settlement", "MyDiocese" }) == "Settlement's Diocese" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "MyDiocese" }) == "Settlement's Diocese" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Settlement", "Empire", "Cities" }) == "Empire Cities" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Empire", "Cities" }) == "Empire Cities" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Settlement", "Empire", "Units" }) == "Empire Units" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Empire", "Units" }) == "Empire Units" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Settlement", "Empire", "Religion", "EmpireDioceses", "Dioceses" }) == "Dioceses following this Religion" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "EmpireDioceses", "Dioceses" }) == "Dioceses following this Religion" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Settlement", "Empire", "Religion", "Empires", "Cities" }) == "Cities of Empires following this Religion" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Empires", "Cities" }) == "Cities of Empires following this Religion" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Settlement", "Empire", "Religion", "EmpireDioceses", "Dioceses", "InfluencedTerritories", "Districts" }) == "matching Districts in Territories following this Religion" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Settlement", "Empire", "CustomNode" }) == "CustomNode",
                "HumanizeSimPath failed on nested wonder/religion paths or prefix-stripping fallback.");

            // Protect existing path contracts (DeepR9C-1 / DeepR9C-2 / Settlement/Districts)
            Assert(OfficialEnglishLocalization.HumanizeSimPath(new[] { "Cities" }) == "Cities" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "OtherEmpire" }) == "OtherEmpire" &&
                   OfficialEnglishLocalization.HumanizeSimPath(new[] { "Settlement", "Districts" }) == "each matching District in this City",
                "HumanizeSimPath regressed existing Cities / OtherEmpire / Settlement/Districts mappings.");

            // (b) Sim Tags
            Assert(OfficialEnglishLocalization.HumanizeSimTag("Tag_Diocese_StateReligion", emptyEn) == "State Religion" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_Diocese_StateReligion", sampleEn) == "Official State Faith" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Unit_HasRangedAttack", emptyEn) == "Ranged Attack Units" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitPrototype_NavalTransport", emptyEn) == "Naval Transport Units" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_Unit_SiegeArtillery", emptyEn) == "Siege Artillery Units" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Effect_UnitPrototype_AirFighter", emptyEn) == "Air Fighter Units" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityFlags_Capital", emptyEn) == "Capital City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("GameEffect_CityFlags_Coastal", emptyEn) == "Coastal City" &&
                   OfficialEnglishLocalization.HumanizeSimTag("Tag_MajorEmpire_Imperialist", emptyEn) == "Tag_MajorEmpire_Imperialist",
                "HumanizeSimTag failed on Tag_Diocese_*, Effect_Unit_*, Effect_UnitPrototype_*, or GameEffect_CityFlags_*.");

            // (c) Sim Properties (keeping NonFollowerCount & InstantBattleWonMoralGain untouched!)
            Assert(OfficialEnglishLocalization.HumanizeSimProperty("ExtensionDistrictsCount", emptyEn) == "Districts" &&
                   OfficialEnglishLocalization.HumanizeSimProperty("InfluencedTerritoryCount", emptyEn) == "Territories following Religion" &&
                   OfficialEnglishLocalization.HumanizeSimProperty("FollowerCount", emptyEn) == "Followers" &&
                   OfficialEnglishLocalization.HumanizeSimProperty("NonFollowerCount", emptyEn) == "NonFollowerCount" &&
                   OfficialEnglishLocalization.HumanizeSimProperty("InfluenceNet", emptyEn) == "Influence" &&
                   OfficialEnglishLocalization.HumanizeSimProperty("VisionRange", emptyEn) == "Vision Range" &&
                   OfficialEnglishLocalization.HumanizeSimProperty("VisionHeight", emptyEn) == "Vision Height" &&
                   OfficialEnglishLocalization.HumanizeSimProperty("InstantBattleWonMoralGain", emptyEn) == "InstantBattleWonMoralGain",
                "HumanizeSimProperty failed on wonder properties or altered NonFollowerCount / InstantBattleWonMoralGain.");

            // (d) Endgame EmpireBonus & SatelliteCityBonuses breakdown labels (offline fallback + live enByKey override)
            string psychicOffline = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_EndGame_PsychicPowers", emptyEn);
            string messiahOffline = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_EndGame_GlobalMessiah", emptyEn);
            string starsOffline = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_EndGame_LeadingFromTheStars", emptyEn);
            string psychicLive = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_EndGame_PsychicPowers", sampleEn);
            string sat1Offline = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_SatelliteCityBonuses1", emptyEn);
            string sat3Offline = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_SatelliteCityBonuses3", emptyEn);
            string sat3Live = OfficialEnglishLocalization.HumanizeBreakdownModifierLabel("Effect_EmpireBonus_SatelliteCityBonuses3", sampleEn);

            Assert(psychicOffline == "Endgame Bonus: Psychic Powers (Effect_EmpireBonus_EndGame_PsychicPowers)" &&
                   messiahOffline == "Endgame Bonus: Global Messiah (Effect_EmpireBonus_EndGame_GlobalMessiah)" &&
                   starsOffline == "Endgame Bonus: Leading From The Stars (Effect_EmpireBonus_EndGame_LeadingFromTheStars)" &&
                   psychicLive == "Endgame Bonus: Psionic Supremacy (Effect_EmpireBonus_EndGame_PsychicPowers)" &&
                   sat1Offline == "Satellite City Bonuses L1 (Effect_EmpireBonus_SatelliteCityBonuses1)" &&
                   sat3Offline == "Satellite City Bonuses L3 (Effect_EmpireBonus_SatelliteCityBonuses3)" &&
                   sat3Live == "Orbital City Bonus L3 (Effect_EmpireBonus_SatelliteCityBonuses3)",
                $"Breakdown label humanization mismatch: psychic='{psychicOffline}', messiah='{messiahOffline}', stars='{starsOffline}', sat3='{sat3Offline}', sat3Live='{sat3Live}'.");

            // Default call via EnginePanelInspector (exercises live bundle if installed on host)
            string panelPsychic = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_EndGame_PsychicPowers");
            string panelSat3 = EnginePanelInspector.FormatBreakdownModifierLabel("Effect_EmpireBonus_SatelliteCityBonuses3");
            Assert(panelPsychic.StartsWith("Endgame Bonus: ", StringComparison.Ordinal) &&
                   panelPsychic.Contains("(Effect_EmpireBonus_EndGame_PsychicPowers)", StringComparison.Ordinal) &&
                   !panelSat3.Equals("Effect_EmpireBonus_SatelliteCityBonuses3", StringComparison.Ordinal) &&
                   panelSat3.Contains("3", StringComparison.Ordinal) &&
                   panelSat3.Contains("(Effect_EmpireBonus_SatelliteCityBonuses3)", StringComparison.Ordinal),
                $"FormatBreakdownModifierLabel failed on Endgame/SatelliteCityBonuses: psychic='{panelPsychic}', sat3='{panelSat3}'.");
        });

        runTest("DeepR15D-3: cities/outposts and missing-settlement queries omit the 1.2KB Settlement HUD Legend (<400 chars for 0 outposts) while full cities and cities/<cityId> keep it intact", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 420);

            // (a) 0 outposts -> crisp <400-char panel with zero HUD legend
            string outpostsEmpty = EnginePanelInspector.InspectPanel(view, "cities", "outposts");
            Assert(outpostsEmpty.Contains("## Owned Outposts (0) [Filter=outposts]", StringComparison.Ordinal) &&
                   outpostsEmpty.Contains("No owned Outposts", StringComparison.Ordinal) &&
                   !outpostsEmpty.Contains("Settlement HUD Legend", StringComparison.Ordinal) &&
                   outpostsEmpty.Length < 400,
                $"cities/outposts (0 outposts) must omit HUD legend and stay <400 chars (got {outpostsEmpty.Length}):\n{outpostsEmpty}");

            // (b) Missing settlement -> omits HUD legend
            string missingCity = EnginePanelInspector.InspectPanel(view, "cities", "999999");
            Assert(missingCity.Contains("No matching controlled settlement", StringComparison.OrdinalIgnoreCase) &&
                   !missingCity.Contains("Settlement HUD Legend", StringComparison.Ordinal),
                $"Missing settlement lookup must omit HUD legend:\n{missingCity}");

            // (c) Full cities and single city <cityId> keep full Settlement HUD Legend intact
            string fullCities = EnginePanelInspector.InspectPanel(view, "cities", null);
            string singleCity = EnginePanelInspector.InspectPanel(view, "cities", "818");
            Assert(fullCities.Contains("Settlement HUD Legend (full human-UI parity", StringComparison.Ordinal) &&
                   singleCity.Contains("Settlement HUD Legend (full human-UI parity", StringComparison.Ordinal),
                "Full view_panel(cities) and view_panel(cities, \"818\") must keep the Settlement HUD Legend intact.");

            // (d) Populated outposts filter also omits the city-workforce HUD legend
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 901UL,
                Name = "Nineveh Camp",
                Status = "Camp",
                MainTerritoryIndex = 7,
                Column = 25,
                Row = 18,
                Population = 2f,
                GrowthNet = 4f
            });
            string outpostsPopulated = EnginePanelInspector.InspectPanel(view, "cities", "outposts");
            Assert(outpostsPopulated.Contains("## Owned Outposts (1) [Filter=outposts]", StringComparison.Ordinal) &&
                   outpostsPopulated.Contains("Nineveh Camp", StringComparison.Ordinal) &&
                   !outpostsPopulated.Contains("Settlement HUD Legend", StringComparison.Ordinal) &&
                   outpostsPopulated.Length < 500,
                $"cities/outposts (1 outpost) must omit HUD legend while listing the outpost:\n{outpostsPopulated}");
        });

        runTest("DeepR15D-4: cultures annotates negative Score < 0 on MAXED Era Stars as [engine 32-bit FixedPoint wrap on maxed total] while keeping positive and zero MAXED scores verbatim", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 420);
            view.Meta.EndGameEraLimit = 6;
            view.EraAndCulture.CurrentEraIndex = 6;
            view.EraAndCulture.EraStarsEarned = 14;
            view.EraAndCulture.EraStarsRequired = 0;
            view.EraAndCulture.EraStars = new List<EraStarDto>
            {
                new()
                {
                    DefinitionName = "Fame_EraStar_Merchant",
                    LocalizedName = "Merchant Stars",
                    Orientation = "Merchant",
                    UnlockedLevel = 3,
                    MaxLevel = 3,
                    CurrentScore = -1670332f,
                    CurrentScoreExact = -1670332m,
                    FameReward = 0f,
                    FameRewardExact = 0m,
                    FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Scientist",
                    LocalizedName = "Scientist Stars",
                    Orientation = "Scientist",
                    UnlockedLevel = 3,
                    MaxLevel = 3,
                    CurrentScore = 72f,
                    CurrentScoreExact = 72m,
                    FameReward = 0f,
                    FameRewardExact = 0m,
                    FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Builder",
                    LocalizedName = "Builder Stars",
                    Orientation = "Builder",
                    UnlockedLevel = 3,
                    MaxLevel = 3,
                    CurrentScore = 0f,
                    CurrentScoreExact = 0m,
                    FameReward = 0f,
                    FameRewardExact = 0m,
                    FameRewardKnown = true
                },
                new()
                {
                    DefinitionName = "Fame_EraStar_Farmer",
                    LocalizedName = "Agrarian Stars",
                    Orientation = "Farmer",
                    UnlockedLevel = 1,
                    MaxLevel = 3,
                    CurrentScore = 80f,
                    CurrentScoreExact = 80m,
                    NextThreshold = 120f,
                    NextThresholdExact = 120m,
                    FameReward = 200f,
                    FameRewardExact = 200m,
                    FameRewardKnown = true
                }
            };

            const string wrapTag = "[engine 32-bit FixedPoint wrap on maxed total]";
            foreach (string? filter in new string?[] { null, "stars" })
            {
                string panel = EnginePanelInspector.InspectPanel(view, "cultures", filter);
                Assert(panel.Contains($"Merchant 3/3 (MAX; Score=-1670332 {wrapTag})", StringComparison.Ordinal),
                    $"Snapshot strip must annotate negative MAXED Merchant score without hiding -1670332 (filter={filter ?? "null"}):\n{panel}");
                Assert(panel.Contains($"Level `3/3` (MAXED) | Score `-1670332` {wrapTag} | No further tier", StringComparison.Ordinal),
                    $"Era Star Progress bullet must annotate negative MAXED Merchant score (filter={filter ?? "null"}):\n{panel}");
                Assert(panel.Contains("Scientist 3/3 (MAX; Score=72)", StringComparison.Ordinal) &&
                       panel.Contains("Level `3/3` (MAXED) | Score `72` | No further tier", StringComparison.Ordinal) &&
                       panel.Contains("Builder 3/3 (MAX; Score=0)", StringComparison.Ordinal) &&
                       panel.Contains("Level `3/3` (MAXED) | Score `0` | No further tier", StringComparison.Ordinal),
                    $"Positive and zero MAXED Era Star scores must stay 100% verbatim without wrap annotation (filter={filter ?? "null"}):\n{panel}");
            }
        });

        runTest("DeepR15D-5: Strict line caps (<= 980), zero LocalEmpire/EffectMapper, and DeepR10B-6 quarter-table hygiene across all Round 15D owned files", () =>
        {
            string root = FindRepoRoot();
            var owned = new (string RelPath, int MaxLines, bool CheckHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Localization/EffectHumanizer.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound15DWondersDedupSimPathsOutpostsAndWrapTests.cs", 980, false)
            };

            foreach (var (relPath, maxLines, checkHygiene) in owned)
            {
                string fullPath = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(fullPath), $"Missing Round 15D file: {relPath}");
                string[] lines = File.ReadAllLines(fullPath);
                Assert(lines.Length > 0 && lines.Length <= maxLines,
                    $"{relPath} has {lines.Length} lines (strict limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string text = string.Join("\n", lines);
                    Assert(!text.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !text.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Production file {relPath} must contain zero LocalEmpire or EffectMapper references.");
                }
            }

            string humanizerSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Localization", "EffectHumanizer.cs"));
            Assert(!humanizerSrc.Contains("Effect_Extension_Base_CityCenter", StringComparison.Ordinal) &&
                   !humanizerSrc.Contains("Effect_Extension_Base_AdministrativeCenter", StringComparison.Ordinal) &&
                   !humanizerSrc.Contains("Effect_Extension_Base_Military", StringComparison.Ordinal),
                "EffectHumanizer.cs must uphold DeepR10B-6 with zero hardcoded Effect_Extension_Base_* quarter literals.");
        });
    }
}
