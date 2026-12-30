using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 29 Track 2 (CliHost Stability Prefix/Wonder/Dual-Sign, 14-into-7 Notifications, Shared Pollution Label,
/// Air Full-CAP/Already-Built Clarity, T93 UX Polish &amp; Multi-Turn Memory Hardening) deterministic offline suite.
/// </summary>
public static class Round29CliHostStabilityNotificationsMemory20Tests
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
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "manuals")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root from test base directory.");
    }

    private static EmpireCompleteHumanView BuildLive0620View(int seat = 0, int turn = 93, int era = 2) =>
        new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "r29_live_test", LoadId = "r29_load_1",
                EmpireIndex = seat, EmpireName = "Phoenicians", Turn = turn, SandboxFrame = 9800,
                WorldWidth = 76, WorldHeight = 43, WorldWrap = true, NumberOfMajorEmpires = 4,
                IsAlive = true, OwnFame = 3200f, OwnFameExact = 3200m, OwnFameRank = 0,
                FameLeaderboardEnabled = true, GameSpeedMultiplier = 1f,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = 0, EmpireName = "Phoenicians", CurrentFactionName = "Civilization_Era2_Phoenicians", Fame = 3200f, FameExact = 3200m, EraIndex = era, Rank = 0, IsSelf = seat == 0, IsAlive = true },
                    new() { EmpireIndex = 1, EmpireName = "Babylonians", CurrentFactionName = "Civilization_Era2_Babylonians", Fame = 2900f, FameExact = 2900m, EraIndex = era, Rank = 1, IsSelf = seat == 1, IsAlive = true }
                }
            },
            EraAndCulture = new EraAndCultureState
            {
                CurrentEraIndex = era, CurrentEraName = $"Era{era}",
                CurrentFactionName = "Civilization_Era2_Phoenicians",
                CurrentFactionLocalizedName = "Phoenicians",
                AffinityOrientation = "Merchant",
                EraStarsEarned = 5, EraStarsRequired = era >= 6 ? 0 : 7, IsNextEraUnlocked = false,
                HistoricalFactionNames = new List<string> { "Civilization_Era0_Tribe", "Civilization_Era2_Phoenicians" }
            },
            Economy = new EconomyAndResourcesState
            {
                MoneyStock = 4000f, MoneyStockExact = 4000m, MoneyNet = 120f, MoneyNetExact = 120m,
                InfluenceStock = 2500f, InfluenceStockExact = 2500m, InfluenceNet = 80f, InfluenceNetExact = 80m,
                ResearchNet = 150f, ResearchNetExact = 150m, FaithTotal = 45f, FaithTotalExact = 45m,
                Stability = 64f, PublicOrderCrisisThreshold = 30f, PublicOrderEcstaticThreshold = 90f,
                CityCap = 4, CityCountingTowardCap = 2
            },
            CultureAndCivics = new CultureAndCivicsState { CivicEffectsPopulatedByBridge = true, AxesUnlocked = true },
            Diplomacy = new DiplomacyCompleteState { GrievanceViewerEmpireIndex = seat, ExpansionActive = true },
            EventsAndNotifications = new EventsAndNotificationsState { NarrativeListComplete = true },
            Map = new MapVisionState { HexTilesIncluded = true, ExploredTileCount = 400, VisibleTileCount = 180 }
        };

    private static TurnNotificationDto MakeStatusCancelNotice(
        int id, int turn, string statusCategory, ulong cityGuid, string cityName, int tileIdx) =>
        new()
        {
            NotificationId = id, ViewerEmpireIndex = 0, Turn = turn, ObservedAtTurn = turn, FirstSeenTurn = turn,
            IsNewThisTurn = true, Priority = "Low", Status = "Unread", Category = "StatusCategoryCanceled",
            PayloadComplete = true,
            Fields = new Dictionary<string, string>
            {
                ["CancelledStatusCategoryDefinitionName"] = statusCategory,
                ["AllEntitiesLocalizedType"] = string.Empty
            },
            Payload = new Dictionary<string, object>
            {
                ["CancelledStatusCategoryDefinitionName"] = statusCategory,
                ["AllEntitiesLocalizedType"] = string.Empty,
                ["Entities"] = new[] { new { EntityGuid = cityGuid, EntityName = cityName, TileIndex = tileIdx } }
            }
        };

    private static bool ContainsOrphanSurrogate(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                    return true;
                i++;
            }
            else if (char.IsLowSurrogate(text[i]))
            {
                return true;
            }
        }
        return false;
    }

    public static void Register(Action<string, Action> run)
    {
        run("R29-T2-P0-1a: Verbatim T93 Sidon stability tooltips strip native gain/Stability prefix, exclude Cultural Wonder, and itemize -130 District fail-closed", () =>
        {
            var sidon = new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Sidon", Status = "City", IsCapital = true,
                Column = 10, Row = 10, TileIndex = 10 * 76 + 10, MainTerritoryIndex = 1,
                AttachedTerritoryIndices = new List<int> { 1, 2 },
                StabilityCurrent = 51f, StabilityTarget = 10f,
                CurrentPublicOrderState = "Contentment", TargetPublicOrderState = "Unrest",
                IsInCrisis = false,
                LiveMeasures = new SettlementLiveMeasuresDto { IsInCrisis = false, PublicOrderMinimum = 0f, PublicOrderMaximum = 100f },
                StabilityTooltipBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "<c=FFFFFF><b>+40</b></c> [PublicOrderColored] Stability as <c=FFFFFF><b>Base</b></c>", Gain = 40f, GainExact = 40m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "<c=FFFFFF><b>+35</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>Infrastructure</b></c>", Gain = 35f, GainExact = 35m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "[Bulletpoint] <c=FFFFFF><b>+20</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>Aqueduct</b></c>", Gain = 20f, GainExact = 20m, BaseValue = "None", BaseValueCode = 0 },
                    new() { Label = "[Bulletpoint] <c=FFFFFF><b>+15</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>Public Fountain</b></c>", Gain = 15f, GainExact = 15m, BaseValue = "None", BaseValueCode = 0 },
                    new() { Label = "<c=FFFFFF><b>+5</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>Stonehenge</b></c> (Cultural Wonder)", Gain = 5f, GainExact = 5m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "<c=FFFFFF><b>+20</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>Ideology</b></c>", Gain = 20f, GainExact = 20m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "<c=FFFFFF><b>+50</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>Capital</b></c>", Gain = 50f, GainExact = 50m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "<c=FFFFFF><b>+10</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>Stationed Units</b></c>", Gain = 10f, GainExact = 10m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "<c=FFFFFF><b>-130</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>District</b></c>", Gain = -130f, GainExact = -130m, BaseValue = "Standard", BaseValueCode = 0 },
                    new() { Label = "<c=FFFFFF><b>-20</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>attached Territories</b></c>", Gain = -20f, GainExact = -20m, BaseValue = "Standard", BaseValueCode = 0 }
                },
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Farmers Quarter [Extension_Base_Food]", DescriptorName = "Extension_Base_Food", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Farmers Quarter [Extension_Base_Food]", DescriptorName = "Extension_Base_Food", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Farmers Quarter [Extension_Base_Food]", DescriptorName = "Extension_Base_Food", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Market Quarter [Extension_Base_Money]", DescriptorName = "Extension_Base_Money", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Market Quarter [Extension_Base_Money]", DescriptorName = "Extension_Base_Money", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Market Quarter [Extension_Base_Money]", DescriptorName = "Extension_Base_Money", SourceType = "District", Gain = -10f, GainExact = -10m },
                    new() { Label = "Stonehenge [Extension_ArtificialWonder_Era1_Stonehenge]", DescriptorName = "Extension_ArtificialWonder_Era1_Stonehenge", SourceType = "District", Gain = 5f, GainExact = 5m }
                }
            };

            var (hdr, lines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(sidon);
            Assert(hdr == "Uncapped=`10%`", $"Sidon verbatim header must equal Uncapped=`10%`, got: {hdr}");
            Assert(!lines.Contains("+35 +35", StringComparison.Ordinal) &&
                   !lines.Contains("-130 -130", StringComparison.Ordinal) &&
                   !lines.Contains("+5 +5", StringComparison.Ordinal) &&
                   !lines.Contains("Stability from", StringComparison.OrdinalIgnoreCase),
                $"Verbatim native tooltip lines must not echo duplicate gains or 'Stability from':\n{lines}");
            Assert(lines.Contains("+40 Base", StringComparison.Ordinal) &&
                   lines.Contains("+35 Infrastructure [incl.: Aqueduct +20, Public Fountain +15]", StringComparison.Ordinal) &&
                   lines.Contains("+5 Stonehenge (Cultural Wonder)", StringComparison.Ordinal) &&
                   lines.Contains("-130 District [Districts: 4x Research Quarter -40, 3x Farmers Quarter -30, 3x Makers Quarter -30, 3x Market Quarter -30]", StringComparison.Ordinal) &&
                   !lines.Contains("Stonehenge +5]", StringComparison.Ordinal),
                $"Sidon verbatim tooltip must nest bullets cleanly and attach exact fail-closed District breakdown:\n{lines}");

            // Same-sign perturbation (-5m) must fail closed and omit [Districts: ...]
            sidon.StabilityBreakdown.Add(new PropertyBreakdownLineDto
            {
                Label = "Extra Quarter [Extension_Base_Food]", DescriptorName = "Extension_Base_Food", SourceType = "District", Gain = -5f, GainExact = -5m
            });
            var (_, perturbed) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(sidon);
            Assert(!perturbed.Contains("[Districts:", StringComparison.Ordinal) &&
                   perturbed.Contains("-130 District", StringComparison.Ordinal),
                $"Mismatched negative District sum must fail closed and omit [Districts: ...]:\n{perturbed}");
        });

        run("R29-T2-P0-1b: Dual-sign District tooltip (+60 & -112), ArtificialWonder Cultural Wonder exclusion, and 1-node unsigned fallback", () =>
        {
            var dualCity = new SettlementCompleteState
            {
                SettlementGuid = 802UL, Name = "Tyre", Status = "City", StabilityTarget = 38f,
                LiveMeasures = new SettlementLiveMeasuresDto { PublicOrderMinimum = 0f, PublicOrderMaximum = 100f },
                StabilityTooltipBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "<c=FFFFFF><b>+40</b></c> [PublicOrderColored] Stability as <c=FFFFFF><b>Base</b></c>", GainExact = 40m },
                    new() { Label = "<c=FFFFFF><b>+60</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>District</b></c>", GainExact = 60m },
                    new() { Label = "<c=FFFFFF><b>+10</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>Cultural Wonders</b></c>", GainExact = 10m },
                    new() { Label = "<c=FFFFFF><b>-112</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>District</b></c>", GainExact = -112m },
                    new() { Label = "<c=FFFFFF><b>+40</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>Capital</b></c>", GainExact = 40m }
                },
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    // Positive districts = +60
                    new() { Label = "Commons Quarter [Extension_Base_Commons]", DescriptorName = "Extension_Base_Commons", SourceType = "District", GainExact = 20m },
                    new() { Label = "Commons Quarter [Extension_Base_Commons]", DescriptorName = "Extension_Base_Commons", SourceType = "District", GainExact = 20m },
                    new() { Label = "Garrison [Extension_Base_Military]", DescriptorName = "Extension_Base_Military", SourceType = "District", GainExact = 20m },
                    // ArtificialWonder whose localized name does not equal "Cultural Wonders" — excluded by hasCulturalWonderTopNode!
                    new() { Label = "Colossus of Rhodes [Extension_ArtificialWonder_Era2_Colossus]", DescriptorName = "Extension_ArtificialWonder_Era2_Colossus", SourceType = "District", GainExact = 10m },
                    // Negative districts = -112
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", GainExact = -10m },
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", GainExact = -10m },
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", GainExact = -10m },
                    new() { Label = "Makers Quarter [Extension_Base_Industry]", DescriptorName = "Extension_Base_Industry", SourceType = "District", GainExact = -10m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", GainExact = -12m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", GainExact = -12m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", GainExact = -12m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", GainExact = -12m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", GainExact = -12m },
                    new() { Label = "Research Quarter [Extension_Base_Science]", DescriptorName = "Extension_Base_Science", SourceType = "District", GainExact = -12m }
                }
            };

            var (dualHdr, dualLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(dualCity);
            Assert(dualHdr == "Uncapped=`38%`", $"Dual-sign city header mismatch: {dualHdr}");
            Assert(dualLines.Contains("+60 District [Districts: 2x Commons Quarter +40, Garrison +20]", StringComparison.Ordinal) &&
                   dualLines.Contains("-112 District [Districts: 6x Research Quarter -72, 4x Makers Quarter -40]", StringComparison.Ordinal) &&
                   !dualLines.Contains("Colossus of Rhodes +10", StringComparison.Ordinal),
                $"Dual-sign District city must itemize BOTH +60 and -112 nodes separately while excluding ArtificialWonder:\n{dualLines}");

            // Single District node unsigned fallback when mixed signs sum to parentGain (-120 = -130 + +10)
            var netSingleCity = new SettlementCompleteState
            {
                SettlementGuid = 803UL, Name = "Byblos", Status = "City", StabilityTarget = 20f,
                StabilityTooltipBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "<c=FFFFFF><b>+140</b></c> [PublicOrderColored] Stability as <c=FFFFFF><b>Base</b></c>", GainExact = 140m },
                    new() { Label = "<c=FFFFFF><b>-120</b></c> [PublicOrderColored] Stability from <c=FFFFFF><b>District</b></c>", GainExact = -120m }
                },
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Makers Quarter", DescriptorName = "Extension_Base_Industry", SourceType = "District", GainExact = -130m },
                    new() { Label = "Garrison", DescriptorName = "Extension_Base_Military", SourceType = "District", GainExact = 10m }
                }
            };
            var (_, netLines) = EnginePanelInspector.FormatStabilityBreakdownWithUncapped(netSingleCity);
            Assert(netLines.Contains("-120 District [Districts: Makers Quarter -130, Garrison +10]", StringComparison.Ordinal),
                $"Single District node must allow unsigned fail-closed fallback when sign-filtered fails:\n{netLines}");
        });

        run("R29-T2-P0-2: Notifications 14-into-7 grouping accounts for all native notices, labels merged multi-status rows, and clarifies [L2.2]", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 93, era: 2);
            view.Settlements = new List<SettlementCompleteState>
            {
                new() { SettlementGuid = 801UL, Name = "Sidon", Status = "City", MainTerritoryIndex = 1, Column = 10, Row = 10, TileIndex = 770 },
                new() { SettlementGuid = 802UL, Name = "Tyre", Status = "City", MainTerritoryIndex = 2, Column = 14, Row = 12, TileIndex = 926 },
                new() { SettlementGuid = 803UL, Name = "Byblos", Status = "City", MainTerritoryIndex = 3, Column = 18, Row = 14, TileIndex = 1082 }
            };
            view.EventsAndNotifications.NotificationCount = 14;
            view.EventsAndNotifications.NotificationsTruncated = false;
            view.EventsAndNotifications.RecentNotifications = new List<TurnNotificationDto>
            {
                // 5 native notices -> 1 merged row (4 distinct ceremonies, 1 duplicated x2)
                MakeStatusCancelNotice(1, 93, "StatusCategory_City_RepeatableFood", 801UL, "Sidon", 770),
                MakeStatusCancelNotice(2, 93, "StatusCategory_City_RepeatableFood", 801UL, "Sidon", 770),
                MakeStatusCancelNotice(3, 93, "StatusCategory_City_RepeatableCulture", 801UL, "Sidon", 770),
                MakeStatusCancelNotice(4, 93, "StatusCategory_City_RepeatableMoney", 801UL, "Sidon", 770),
                MakeStatusCancelNotice(5, 93, "StatusCategory_City_RepeatablePublicOrder", 801UL, "Sidon", 770),
                // 3 identical native notices -> 1 deduped row (×3)
                MakeStatusCancelNotice(6, 93, "StatusCategory_City_RepeatableMoney", 802UL, "Tyre", 926),
                MakeStatusCancelNotice(7, 93, "StatusCategory_City_RepeatableMoney", 802UL, "Tyre", 926),
                MakeStatusCancelNotice(8, 93, "StatusCategory_City_RepeatableMoney", 802UL, "Tyre", 926),
                // 2 native notices -> 1 merged row (2 distinct ceremonies)
                MakeStatusCancelNotice(9, 93, "StatusCategory_City_RepeatableFood", 803UL, "Byblos", 1082),
                MakeStatusCancelNotice(10, 93, "StatusCategory_City_RepeatableCulture", 803UL, "Byblos", 1082),
                // 4 other distinct alerts -> 4 rows (total 7 grouped rows from 14 native notices)
                new() { NotificationId = 11, ViewerEmpireIndex = 0, Turn = 93, ObservedAtTurn = 93, FirstSeenTurn = 93, IsNewThisTurn = true, Priority = "High", Status = "Unread", Category = "TechnologyCompleted", PayloadComplete = true, Summary = "TechnologyCompleted: Masonry" },
                new() { NotificationId = 12, ViewerEmpireIndex = 0, Turn = 93, ObservedAtTurn = 93, FirstSeenTurn = 93, IsNewThisTurn = true, Priority = "Medium", Status = "Unread", Category = "PopulationGained", PayloadComplete = true, Summary = "PopulationGained: Sidon" },
                new() { NotificationId = 13, ViewerEmpireIndex = 0, Turn = 93, ObservedAtTurn = 93, FirstSeenTurn = 93, IsNewThisTurn = true, Priority = "High", Status = "Unread", Category = "EraStarUnlocked", PayloadComplete = true, Summary = "EraStarUnlocked: Builder" },
                new() { NotificationId = 14, ViewerEmpireIndex = 0, Turn = 93, ObservedAtTurn = 93, FirstSeenTurn = 93, IsNewThisTurn = true, Priority = "Medium", Status = "Unread", Category = "CuriosityCollected", PayloadComplete = true, Summary = "CuriosityCollected: Science" }
            };

            string panel = EnginePanelInspector.InspectPanel(view, "notifications", null);
            Assert(panel.Contains("Received 14/14 native notices (displayed as 7 grouped rows below — all 14 accounted for). Incomplete list=False.", StringComparison.Ordinal),
                $"Notifications header must explain 14 native notices collapsed into 7 grouped rows:\n{panel}");
            Assert(panel.Contains("(5 notices merged)", StringComparison.Ordinal) &&
                   panel.Contains("(2 notices merged)", StringComparison.Ordinal) &&
                   panel.Contains("(×3)", StringComparison.Ordinal),
                $"Notifications rows must show (N notices merged) on merged multi-status rows and (×3) on identical duplicates:\n{panel}");

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            Assert(prompt.Contains("Showing 7/7 grouped alert rows (14 native notices) — full list: `view_panel(tab=\"notifications\")`", StringComparison.Ordinal),
                $"[L2.2] must clarify grouped alert rows vs native notice count:\n{prompt}");
        });

        run("R29-T2-P1-1: rules:pollution and economy ladder disambiguate shared 'Polluted' status label and render Level=L{lvl} ({levelName})", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 320, era: 6);
            view.Economy.PollutionEnabled = true;
            view.Economy.GlobalPollutionStockExact = 12000m;
            view.Economy.GlobalPollutionNetExact = 200m;
            view.Economy.GlobalEndGamePollutionThresholdExact = 50000m;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 320, SandboxFrame = 9800,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    IsPollutionDisabled = false, HasWorldPollutionStarted = true,
                    AtmospherePollutionLevel = 1, AtmospherePollutionLevelName = "Moderate Pollution",
                    AtmospherePollutionStatusName = "Polluted",
                    AtmosphereWorldSizeFactorExact = 1.5m,
                    WorldAtmospherePollutionStockExact = 12000m, WorldAtmospherePollutionNetExact = 200m,
                    NextAtmospherePollutionThresholdExact = 20000m, TurnsToNextAtmosphereThresholdExact = 40m,
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                    {
                        new() { Level = 0, LevelName = "Low", ThresholdExact = 5000m, StatusName = "Polluted", TopPolluterFameBonusExact = -250m },
                        new() { Level = 1, LevelName = "Moderate", ThresholdExact = 10000m, StatusName = "Polluted", TopPolluterFameBonusExact = -500m },
                        new() { Level = 2, LevelName = "High", ThresholdExact = 20000m, StatusName = "Polluted", TopPolluterFameBonusExact = -1000m }
                    }
                }
            };

            string rulesViewOnly = CurrentRulesPanel.Format(view, null, null, "pollution");
            Assert(rulesViewOnly.Contains("Level=L1 (Moderate Pollution)", StringComparison.Ordinal) &&
                   rulesViewOnly.Contains("AppliedStatus=Polluted", StringComparison.Ordinal) &&
                   rulesViewOnly.Contains("[CURRENT]", StringComparison.Ordinal) &&
                   rulesViewOnly.Contains("shared status label \"Polluted\"", StringComparison.Ordinal),
                $"View-only rules:pollution must render Level=L1 (Moderate Pollution), AppliedStatus=, and shared Polluted note:\n{rulesViewOnly}");

            var liveRules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId,
                PollutionAndClimate = new PollutionAndClimateRulesDto
                {
                    PollutionDefinitionName = "PollutionDefinition_Standard", IsPollutionDisabled = false,
                    WorldSizeFactorExact = 1.5m, MajorEmpireCount = 4,
                    BaseEndGamePollutionThresholdExact = 33333m, EffectiveEndGamePollutionThresholdExact = 50000m,
                    AtmosphereTiers = new List<PollutionTierRuleDto>
                    {
                        new() { LevelIndex = 0, BaseThresholdExact = 3333m, EffectiveThresholdExact = 5000m, StatusName = "Status_Atmo_L0", LocalizedStatusName = "Polluted" },
                        new() { LevelIndex = 1, BaseThresholdExact = 6667m, EffectiveThresholdExact = 10000m, StatusName = "Status_Atmo_L1", LocalizedStatusName = "Polluted" }
                    },
                    TerritoryTiers = new List<PollutionTierRuleDto>
                    {
                        new() { LevelIndex = 0, BaseThresholdExact = 10m, EffectiveThresholdExact = 10m, StatusName = "Status_Terr_L0", LocalizedStatusName = "Low Pollution" },
                        new() { LevelIndex = 1, BaseThresholdExact = 30m, EffectiveThresholdExact = 30m, StatusName = "Status_Terr_L1", LocalizedStatusName = "High Pollution" }
                    }
                }
            };
            string rulesLive = CurrentRulesPanel.Format(view, liveRules, null, "pollution");
            Assert(rulesLive.Contains("AppliedStatus=Polluted (Status_Atmo_L1)", StringComparison.Ordinal) &&
                   rulesLive.Contains("shared status label \"Polluted\"", StringComparison.Ordinal) &&
                   !rulesLive.Contains("shared status label \"Low Pollution\"", StringComparison.Ordinal),
                $"Live rules:pollution must emit AppliedStatus= and shared status note ONLY for shared labels:\n{rulesLive}");

            string econ = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econ.Contains("shared status label \"Polluted\"", StringComparison.Ordinal),
                $"Economy Atmosphere Pollution Ladder must note shared 'Polluted' status label:\n{econ}");
        });

        run("R29-T2-P1-2: military:air omits contradictory '; raw=Idle' on full/partial CAP, annotates already-built zero-site airfields, and says 'No built air/missile spawn'", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 356, era: 6);
            int airTile1 = 5 * 76 + 5;
            int airTile2 = 8 * 76 + 10;
            view.Military.AirportTileIndices.Add(airTile1);
            view.Military.AirportTileIndices.Add(airTile2);
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 44001UL, OwnerEmpireIndex = 0, Column = 5, Row = 5, TileIndex = airTile1,
                SquadronState = "Idle", UnitCount = 2, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 101UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 102UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true }
                }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 44002UL, OwnerEmpireIndex = 0, Column = 10, Row = 8, TileIndex = airTile2,
                SquadronState = "Idle", UnitCount = 4, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 201UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 202UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 203UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false },
                    new() { UnitGuid = 204UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = false }
                }
            });
            view.Military.OwnSquadrons.Add(new SquadronCompleteState
            {
                SquadronGuid = 44003UL, OwnerEmpireIndex = 0, Column = 10, Row = 8, TileIndex = airTile2,
                SquadronState = "Moving", UnitCount = 2, OwnRosterVerified = true, IsLockedByBattle = false, IsLockedByAirStrike = false,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 301UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true },
                    new() { UnitGuid = 302UL, DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", HealthRatio = 1f, MovementRatio = 1f, IsPatrolling = true }
                }
            });

            for (int c = 1; c <= 4; c++)
            {
                var city = new SettlementCompleteState
                {
                    SettlementGuid = (ulong)(900 + c), Name = $"City{c}", Status = "City", MainTerritoryIndex = c,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Extension_Base_Airfield", Category = "Air", IsPositionable = true, IsAvailable = true, ValidPlacementTilesTotalCount = 0, ValidPlacementTilesTruncated = false, ProductionCostExact = 600m },
                        new() { DefinitionName = "AirUnit_Era6_Common_MultiRoleFighters", Category = "Air", IsPositionable = false, IsAvailable = c == 1, FailureFlags = c == 1 ? "None" : "NoAirSpawnPointAvailable", ProductionCostExact = 900m }
                    }
                };
                if (c == 1)
                {
                    city.Districts.Add(new DistrictCompleteState { DistrictGuid = 9901UL, DefinitionName = "Extension_Base_Airfield", DistrictType = "Extension", TileIndex = airTile1, Column = 5, Row = 5, Status = "Normal" });
                    city.UnitSpawnSlots.Add(new UnitSpawnSlotDto { UnitSpawnType = "Air", HasSpawnPoint = true, TileIndex = airTile1 });
                }
                view.Settlements.Add(city);
            }

            string airPanel = EnginePanelInspector.InspectPanel(view, "military", "air");
            string milPanel = EnginePanelInspector.InspectPanel(view, "military", null);
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;

            Assert(airPanel.Contains("Patrolling (2/2) |", StringComparison.Ordinal) &&
                   airPanel.Contains("Partial CAP (2/4 patrolling, 2 idle) |", StringComparison.Ordinal) &&
                   airPanel.Contains("Patrolling (2/2; engineState=Moving)", StringComparison.Ordinal) &&
                   !airPanel.Contains("; raw=Idle", StringComparison.Ordinal) &&
                   milPanel.Contains("State=`Patrolling (2/2)`", StringComparison.Ordinal) &&
                   milPanel.Contains("State=`Partial CAP (2/4 patrolling, 2 idle)`", StringComparison.Ordinal) &&
                   prompt.Contains("State=`Patrolling (2/2)`", StringComparison.Ordinal) &&
                   !prompt.Contains("; raw=Idle", StringComparison.Ordinal),
                $"Full/Partial CAP must omit '; raw=Idle' while retaining '; engineState=...' for non-Idle states:\nAIR:\n{airPanel}");

            Assert(airPanel.Contains("Unlocked facilities — 0 valid placement tiles for new/additional build in this city:", StringComparison.Ordinal) &&
                   airPanel.Contains("Extension_Base_Airfield (1 already built @ (5,5), 0 tiles for an additional copy, Ind=600)", StringComparison.Ordinal) &&
                   airPanel.Contains("No built air/missile spawn", StringComparison.Ordinal) &&
                   !airPanel.Contains("No active spawn", StringComparison.Ordinal),
                $"AirProduction must annotate already-built airfields and say 'No built air/missile spawn':\n{airPanel}");
        });

        run("R29-T2-P1-3: Battle militia virtual armyId=5066 + strategicUnitId + XP cross-link, besieged timing, city counts & SiegeForceStrength", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 93, era: 2);
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 5001UL, OwnerEmpireIndex = 0, Column = 12, Row = 10, TileIndex = 10 * 76 + 12, TerritoryIndex = 1,
                Units = new List<UnitCompleteState>
                {
                    new()
                    {
                        UnitGuid = 6001UL, DefinitionName = "LandUnit_Era2_Common_Swordsmen", LocalizedName = "Swordsmen",
                        HealthRatio = 0.9f, MovementRatio = 1f, VeterancyLevel = 2f, Experience = 24f,
                        OwnCondition = new OwnUnitConditionDto { ExperienceToNextLevelExact = 16m, IsMaxVeterancyLevel = false }
                    },
                    new()
                    {
                        UnitGuid = 6002UL, DefinitionName = "LandUnit_Era2_Common_Archers", LocalizedName = "Archers",
                        HealthRatio = 1f, MovementRatio = 1f, VeterancyLevel = 3f, Experience = 100f,
                        OwnCondition = new OwnUnitConditionDto { ExperienceToNextLevelExact = 0m, IsMaxVeterancyLevel = true }
                    }
                }
            });
            var battle = new BattleCompleteState
            {
                BattleGuid = 93001UL, BattleType = "Siege", BattleState = "ContenderRound",
                CurrentRound = 1, MaximumRoundCount = 3, BattleColumn = 10, BattleRow = 10, BattleTileIndex = 10 * 76 + 10,
                AttackerEmpireIndex = 1, DefenderEmpireIndex = 0, EmpirePlayingIndex = 0,
                ViewerTurn = new BattleViewerTurnDto
                {
                    EmpireIndex = 0, ViewerRole = "Defender", OwnGroupRole = "Defender", BattleState = "ContenderRound",
                    CurrentTurn = 93, PlayerControlEnabled = true, OwnContenderVerified = true
                },
                BattleUnits = new List<BattleUnitDto>
                {
                    new() { EmpireIndex = 0, OwnBattleUnitGuid = 7101UL, DefinitionName = "LandUnit_Era2_Common_Swordsmen", LocalizedName = "Swordsmen", State = "Idle", TileIndex = 10 * 76 + 10, Column = 10, Row = 10, IsVisibleToViewer = true, CombatHealthRatio = 0.9f },
                    new() { EmpireIndex = 0, OwnBattleUnitGuid = 7102UL, DefinitionName = "Militia_Era2", LocalizedName = "Militia", State = "Idle", TileIndex = 10 * 76 + 11, Column = 11, Row = 10, IsVisibleToViewer = true, CombatHealthRatio = 1f },
                    new() { EmpireIndex = 0, OwnBattleUnitGuid = 7103UL, DefinitionName = "LandUnit_Era2_Common_Archers", LocalizedName = "Archers", State = "Idle", TileIndex = 10 * 76 + 12, Column = 12, Row = 10, IsVisibleToViewer = true, CombatHealthRatio = 1f }
                },
                Report = new BattleReportDto
                {
                    Available = true, RoundCount = 1,
                    Units = new List<BattleReportUnitDto>
                    {
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 7101UL, UnitGuid = 6001UL, ArmyGuid = 5001UL,
                            DefinitionName = "LandUnit_Era2_Common_Swordsmen", LocalizedName = "Swordsmen",
                            BattleUnitState = "Idle", TileIndex = 10 * 76 + 10, Column = 10, Row = 10,
                            HealthRatio = 0.9f, CombatStrengthExact = 32m, IsVisibleToViewer = true,
                            ViewerTurn = new BattleViewerUnitTurnDto { MovementRatio = 1f, VeterancyLevel = 2f, IsTurnFinished = false, IsDeployedAndIdle = true }
                        },
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 7102UL, UnitGuid = 0UL, ArmyGuid = 5066UL,
                            DefinitionName = "Militia_Era2", LocalizedName = "Militia",
                            BattleUnitState = "Idle", TileIndex = 10 * 76 + 11, Column = 11, Row = 10,
                            HealthRatio = 1f, CombatStrengthExact = 22m, IsVisibleToViewer = true,
                            ViewerTurn = new BattleViewerUnitTurnDto { MovementRatio = 1f, VeterancyLevel = 0f, IsTurnFinished = false, IsDeployedAndIdle = true }
                        },
                        new()
                        {
                            EmpireIndex = 0, BattleUnitGuid = 7103UL, UnitGuid = 6002UL, ArmyGuid = 5001UL,
                            DefinitionName = "LandUnit_Era2_Common_Archers", LocalizedName = "Archers",
                            BattleUnitState = "Idle", TileIndex = 10 * 76 + 12, Column = 12, Row = 10,
                            HealthRatio = 1f, CombatStrengthExact = 28m, IsVisibleToViewer = true,
                            ViewerTurn = new BattleViewerUnitTurnDto { MovementRatio = 1f, VeterancyLevel = 3f, IsTurnFinished = false, IsDeployedAndIdle = true }
                        }
                    }
                }
            };
            view.Military.ActiveBattles.Add(battle);

            string battlePanel = EnginePanelInspector.InspectPanel(view, "military", "battle:93001");
            Assert(battlePanel.Contains("battleUnitId=7101 strategicUnitId=6001 armyId=5001 @", StringComparison.Ordinal) &&
                   battlePanel.Contains("battleUnitId=7102 armyId=5066 (city militia/garrison virtual battle army — not in strategic OwnArmies)", StringComparison.Ordinal),
                $"BattleTurnPanel must emit strategicUnitId and annotate virtual militia armyId=5066:\n{battlePanel}");

            string? cardRegular = EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 7101UL);
            string? cardMilitia = EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 7102UL);
            string? cardMaxVet = EnginePanelInspector.TryRenderOwnBattleUnitInspection(view, 7103UL);
            Assert(cardRegular != null &&
                   cardRegular.Contains("Veterancy=2", StringComparison.Ordinal) &&
                   cardRegular.Contains("XP=24, XPToNextLevel=16", StringComparison.Ordinal) &&
                   !cardRegular.Contains("city militia/garrison", StringComparison.Ordinal),
                $"Own tactical card must show Veterancy and cross-linked strategic XP/XPToNextLevel:\n{cardRegular}");
            Assert(cardMilitia != null &&
                   cardMilitia.Contains("armyId=5066 (city militia/garrison virtual battle army — not in strategic OwnArmies)", StringComparison.Ordinal),
                $"Militia tactical card must annotate virtual battle armyId=5066:\n{cardMilitia}");
            Assert(cardMaxVet != null && cardMaxVet.Contains("XPToNextLevel=MaxLevel", StringComparison.Ordinal),
                $"Max-veterancy tactical card must show XPToNextLevel=MaxLevel:\n{cardMaxVet}");

            // Besieged queue timing & BuyoutLedger wording
            var besiegedCity = new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Sidon", Status = "City", CityFlags = "Besieged",
                Yields = new FimsDto { Industry = 60f },
                ConstructionQueue = new List<QueuedConstructionDto>
                {
                    new()
                    {
                        QueueIndex = 0, DefinitionName = "Extension_Base_Food", ProductionCostExact = 300m, InvestedProductionExact = 180m,
                        Presentation = new() { Started = true, RemainingProductionTurns = 2, ProductionTurns = 5, ProductionGainExact = 60m, ConstructionQueueFrame = 100 }
                    }
                }
            };
            var timing = ConstructionQueueTiming.For(besiegedCity.ConstructionQueue[0], besiegedCity, view);
            string nativeProg = BuyoutLedger.NativeProgress(besiegedCity.ConstructionQueue[0], timing);
            Assert(timing.Observation == " [besieged — city production paused/uncertain while under siege; pre-siege UI quote=2t incl. reserve]" &&
                   nativeProg.Contains("base build time from 0 reserve 5t", StringComparison.Ordinal),
                $"Besieged queue timing / NativeProgress mismatch:\nOBS={timing.Observation}\nPROG={nativeProg}");

            // Occupied stability average + UI controlled cities / occupied home / captured foreign
            view.Economy.CityCounts = new EmpireCityCountsDto
            {
                ViewerEmpireIndex = 0, Turn = 93, SandboxFrame = 9800,
                SettlementCount = 3m, CityCount = 2m, CityInConstructionCount = 0m, OccupiedCityCount = 1m, CapturedCityCount = 0m
            };
            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
            Assert(prompt.Contains("avg across 3 cities (2 controlled + 1 occupied)", StringComparison.Ordinal) &&
                   prompt.Contains("UI controlled cities=2, settlements=3, in construction=0, occupied home=1, captured foreign=0", StringComparison.Ordinal),
                $"[L2.3] must clarify controlled/occupied stability avg and city count labels:\n{prompt}");

            // SiegeForceStrength wording
            var siege = new SiegeSummaryDto
            {
                BattleGuid = 93001UL, SettlementGuid = 801UL, SettlementName = "Sidon", Column = 10, Row = 10,
                BesiegerEmpireIndex = 1, DefenderEmpireIndex = 0, ViewerRole = "Defender", SiegeState = "Siege",
                BesiegersCombatStrength = 120f, BesiegersCombatStrengthExact = 120m,
                DefendersCombatStrength = 95f, DefendersCombatStrengthExact = 95m
            };
            string siegeLine = EnginePanelInspector.FormatSiegeLine(siege, view);
            Assert(siegeLine.Contains("SiegeForceStrength (local siege armies + militia): Besiegers=`120` vs Defenders=`95`", StringComparison.Ordinal),
                $"Siege line must clarify SiegeForceStrength (local siege armies + militia):\n{siegeLine}");
        });

        run("R29-T2-P2-1 & Hygiene: Memory newline/2400-char cap, UTF-16 surrogate guard, L2.1 rejection cap, allowLegacyDb, fractional 0.25m cost, line caps & zero secrets", () =>
        {
            var view = BuildLive0620View(seat: 0, turn: 93, era: 2);

            // 1. EmpireStrategicMemoryStore: newline normalization & 2400-char ceiling on TurnChronicle + PinnedMilestones
            var nb = EmpireStrategicMemoryStore.UpdateNotebook(
                runDirectory: null, view: view, turn: 93,
                pinMilestone: "Line1\r\nLine2\n- InjectedBullet",
                turnNote: "First\r\nSecond\n" + new string('x', 2600));
            Assert(nb.PinnedMilestones.Count == 1 &&
                   !nb.PinnedMilestones[0].Contains('\n') && !nb.PinnedMilestones[0].Contains('\r') &&
                   nb.PinnedMilestones[0].Contains("Line1 Line2 - InjectedBullet", StringComparison.Ordinal),
                $"PinnedMilestones must normalize CR/LF to single space: '{nb.PinnedMilestones.FirstOrDefault()}'");
            Assert(nb.TurnChronicle.Count == 1 &&
                   !nb.TurnChronicle[0].Contains('\n') && !nb.TurnChronicle[0].Contains('\r') &&
                   nb.TurnChronicle[0].Length <= EmpireStrategicMemoryStore.HardChronicleEntryCharCeiling &&
                   nb.TurnChronicle[0].EndsWith("...", StringComparison.Ordinal),
                $"TurnChronicle must normalize CR/LF and enforce <= 2400 char ceiling (len={nb.TurnChronicle.FirstOrDefault()?.Length}).");

            // Merged same-turn chronicle also enforces 2400-char ceiling & newline normalization
            var nbMerge = new EmpireStrategicNotebookDto { EmpireIndex = 0, LastUpdatedTurn = 93 };
            EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(nbMerge, 93, new string('a', 1500), false);
            EmpireStrategicMemoryStore.UpsertDeduplicatedTurnChronicle(nbMerge, 93, "End\r\n" + new string('b', 1500), true);
            Assert(nbMerge.TurnChronicle.Count == 1 &&
                   !nbMerge.TurnChronicle[0].Contains('\n') && !nbMerge.TurnChronicle[0].Contains('\r') &&
                   nbMerge.TurnChronicle[0].Length <= EmpireStrategicMemoryStore.HardChronicleEntryCharCeiling,
                $"Merged TurnChronicle entry must normalize newlines and stay <= 2400 chars (len={nbMerge.TurnChronicle[0].Length}).");

            // 2. StrategicNotebookPromptRenderer UTF-16 high-surrogate boundary safety in TruncateWithEllipsis
            // Place a surrogate pair (U+1F680 🚀, 2 UTF-16 chars) right across (MaxPinChars - 3)
            int pinCut = PromptBudget.MaxPinChars - 3;
            string emojiStraddlingPin = new string('p', pinCut - 1) + "\U0001F680" + "tail";
            int digestCut = PromptBudget.ChronicleDigestChars - 3;
            string emojiStraddlingDigest = new string('d', digestCut - 1) + "\U0001F680" + "tail";
            int secCut = PromptVerbosity.Full.MaxL4SectionChars - 3;
            string emojiStraddlingSection = new string('s', secCut - 1) + "\U0001F680" + "tail";
            var nbSurrogate = new EmpireStrategicNotebookDto
            {
                EmpireIndex = 0, LastUpdatedTurn = 93,
                GrandStrategyAndEraPlan = emojiStraddlingSection,
                PinnedMilestones = new List<string> { emojiStraddlingPin },
                TurnChronicle = Enumerable.Range(1, 20).Select(i => i == 1 ? emojiStraddlingDigest : $"[T{i}] ok").ToList()
            };
            string renderedMem = StrategicNotebookPromptRenderer.RenderForPrompt(nbSurrogate, PromptVerbosity.Full);
            Assert(!ContainsOrphanSurrogate(renderedMem),
                "StrategicNotebookPromptRenderer.TruncateWithEllipsis must never split a UTF-16 surrogate pair.");

            // 3. [L2.1] previousTurnRejections bounded to last 8 unique, 180 chars each
            var rejections = new List<string>();
            for (int i = 1; i <= 12; i++)
                rejections.Add($"Rejection #{i}: " + new string((char)('a' + (i % 26)), 220));
            rejections.Add(rejections[^1]); // exact duplicate at tail
            string promptRej = TurnPromptAssembler.Assemble(
                view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals")),
                previousTurnRejections: rejections).PromptMarkdown;
            string rejLine = promptRej.Split('\n').Select(l => l.TrimEnd('\r'))
                .FirstOrDefault(l => l.Contains("Previous Turn Unresolved Tool Errors", StringComparison.Ordinal)) ?? string.Empty;
            string rejPayload = rejLine.Split(")**: ", 2, StringSplitOptions.None)[1];
            string[] rejItems = rejPayload.Split(" | ", StringSplitOptions.None);
            Assert(rejItems.Length == 8 &&
                   rejItems.All(x => x.Length <= 180) &&
                   rejItems[0].StartsWith("Rejection #5:", StringComparison.Ordinal) &&
                   rejItems[^1].StartsWith("Rejection #12:", StringComparison.Ordinal),
                $"previousTurnRejections must keep last 8 unique items <= 180 chars each (count={rejItems.Length}):\n{rejLine}");

            // 4. MandatoryDecisionService passes allowLegacyDb: !current explicitly & never loads LegacyMercuryDb on live 0.6.20
            string root = FindRepoRoot();
            string mdsSrc = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "MandatoryDecisionService.cs"));
            Assert(mdsSrc.Contains("ExpandNarrativeEffectToken(el, ne.DefinitionName, allowLegacyDb: !current)", StringComparison.Ordinal),
                "MandatoryDecisionService must pass allowLegacyDb: !current explicitly into ExpandNarrativeEffectToken.");
            OfficialEnglishLocalization.ResetLegacyMercuryDbForTest();
            long beforeLegacy = OfficialEnglishLocalization.LegacyMercuryDbAccessCount;
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 801UL, Name = "Sidon", Status = "City", Column = 10, Row = 10 });
            view.EventsAndNotifications.HasPendingNarrativeChoice = true;
            view.EventsAndNotifications.PendingNarrativeEvents.Add(new NarrativeEventDto
            {
                EventGuid = 777UL, DefinitionName = "NarrativeEvent_Test", Title = "Civic Choice", Description = "Pick",
                TargetEntityGuid = 801UL, TargetColumn = 10, TargetRow = 10,
                Choices = new List<NarrativeChoiceDto>
                {
                    new()
                    {
                        ChoiceIndex = 0, Title = "Option A", IsAvailable = true,
                        Effects = new List<NarrativeEffectDto>
                        {
                            new() { Kind = "SimulationEventEffect_ApplyStatus", DefinitionNames = new() { "Status_City_Test" }, EffectLines = new() { "+5 Stability" } }
                        }
                    }
                }
            });
            _ = MandatoryDecisionService.EvaluateAll(view);
            Assert(!OfficialEnglishLocalization.IsLegacyMercuryDbLoaded &&
                   OfficialEnglishLocalization.LegacyMercuryDbAccessCount == beforeLegacy,
                "Live 0.6.20 narrative event evaluation must never touch LegacyMercuryDb.");

            // 5. Batch2PromptFormatters fractional (0, 0.5] costs rendered (preferring *Exact)
            var fracView = BuildLive0620View(seat: 0, turn: 93, era: 2);
            fracView.Meta.BridgeVersion = "0.6.15";
            fracView.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 801UL, Name = "Sidon", Status = "City", Column = 10, Row = 10,
                SettlementActionSummaries = new List<SettlementActionSummaryDto>
                {
                    new() { OperationName = "procession", AvailabilityKnown = true, CanDoNow = true, IsAvailable = true, MoneyCost = 0.25f, MoneyCostExact = 0.25m, InfluenceCost = 0.4f, InfluenceCostExact = 0.4m },
                    new() { OperationName = "sacrifice", AvailabilityKnown = true, CanDoNow = true, IsAvailable = true, PopulationCost = 0.5f, PopulationCostExact = 0.5m },
                    new() { OperationName = "inquisition", AvailabilityKnown = true, CanDoNow = true, IsAvailable = true, Cost = 0.25f, CostExact = 0.25m, CurrencyType = "Influence" }
                }
            });
            string fracPrompt = TurnPromptAssembler.Assemble(fracView, new ManualRepository(Path.Combine(root, "manuals"))).PromptMarkdown;
            Assert(fracPrompt.Contains("procession=READY(0.25 Money+0.4 Inf)", StringComparison.Ordinal) &&
                   fracPrompt.Contains("sacrifice=READY(0.5 Pop)", StringComparison.Ordinal) &&
                   fracPrompt.Contains("inquisition=READY(0.25 Influence)", StringComparison.Ordinal),
                $"Fractional (0, 0.5] settlement action costs must never be hidden:\n{fracPrompt}");

            // 6. Hygiene: ALL CliHost .cs <= 970 lines, ALL manuals <= 807 chars/line, zero secrets
            var oversizedCli = new List<string>();
            foreach (string cs in Directory.EnumerateFiles(Path.Combine(root, "src", "HumankindArena.CliHost"), "*.cs", SearchOption.AllDirectories))
            {
                int count = File.ReadAllLines(cs).Length;
                if (count > 970)
                    oversizedCli.Add($"{Path.GetRelativePath(root, cs)}({count})");
            }
            Assert(oversizedCli.Count == 0, "CliHost file(s) exceed 970 lines: " + string.Join(", ", oversizedCli));

            var longManualLines = new List<string>();
            foreach (string md in Directory.EnumerateFiles(Path.Combine(root, "manuals"), "*.md", SearchOption.AllDirectories))
            {
                string[] mdLines = File.ReadAllLines(md);
                for (int i = 0; i < mdLines.Length; i++)
                {
                    if (mdLines[i].Length > 807)
                        longManualLines.Add($"{Path.GetFileName(md)}:{i + 1}({mdLines[i].Length})");
                }
            }
            Assert(longManualLines.Count == 0, "Manual line(s) exceed 807 chars: " + string.Join(", ", longManualLines));

            var secretRx = new Regex(@"(?:sk-[A-Za-z0-9]{20,}|ghp_[A-Za-z0-9]{20,}|AIza[0-9A-Za-z\-_]{20,})", RegexOptions.CultureInvariant);
            foreach (string path in new[]
            {
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "StabilityBreakdownFormatter.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "EmpireAndNotificationPanels.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Prompts", "Sections", "CoreAndEconomyPromptSection.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "EconomyAndTradePanels.Pollution.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "FieldOperationsPanel.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "AirProduction.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "BattleTurnPanel.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryRosterDetail.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "ConstructionQueueTiming.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "BuyoutLedger.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "SettlementInputs.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "Batch2PanelRendering.Siege.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "EmpireStrategicMemoryStore.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Prompts", "PromptMemoryRenderer.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "MandatoryDecisionService.cs"),
                Path.Combine(root, "src", "HumankindArena.CliHost", "Prompts", "Batch2PromptFormatters.cs"),
                Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "Round29CliHostStabilityNotificationsMemory20Tests.cs")
            })
            {
                string text = File.ReadAllText(path);
                Assert(!secretRx.IsMatch(text), $"Secret token detected in {path}.");
            }
        });
    }
}
