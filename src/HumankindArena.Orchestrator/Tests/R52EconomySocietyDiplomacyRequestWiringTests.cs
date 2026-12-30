using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// R52: Verifies every economy, city, society, diplomacy, religion, pollution, and terraformation
/// native Request* audited in R42-route-matrix.csv is constructed in Bridge, routed/discoverable
/// via view_panel headers, and enforces strict seat, ownership, and FoW isolation.
/// </summary>
public static class R52EconomySocietyDiplomacyRequestWiringTests
{
    private static readonly string[] Required31Requests =
    {
        "RequestConstructibleDistrictPrerequisites",
        "RequestConstructibleResourcePrerequisites",
        "RequestConstructibleUnlockFailureFlags",
        "RequestCulturalOsmosisSaleItem",
        "RequestDiplomaticAbilityEffectEvaluation",
        "RequestDiplomaticMoraleDetails",
        "RequestDistrictPlacementEvaluation",
        "RequestDistrictPlacementFailures",
        "RequestDistrictPropertiesEvaluation",
        "RequestEmpireWideConstructionPlacement",
        "RequestFaithBreakdown",
        "RequestInfluenceBreakdown",
        "RequestLiberateCityFailures",
        "RequestMergeCityCosts",
        "RequestMinorFactionOrientationTendency",
        "RequestMinorFactionRelationEvaluation",
        "RequestMinorTreatyEffectEvaluation",
        "RequestNarrativeEventChoiceIdeologyEffects",
        "RequestNarrativeEventDetails",
        "RequestNationalProjectCostReduction",
        "RequestPollutionTerritoryBreakdown",
        "RequestReligionDetails",
        "RequestResourceAccessBreakdown",
        "RequestResourceDepositExtractionBreakdown",
        "RequestSettlementImprovementGainsEvaluation",
        "RequestSettlementOutputsPreview",
        "RequestSimulationEventEffectsMultipleEvaluations",
        "RequestSphereOfInfluenceWithOtherEmpire",
        "RequestStatusInfosEffectsEvaluation",
        "RequestTerraformationPlacementEvaluation",
        "RequestTradeRoadCount"
    };

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var dir = new DirectoryInfo(start);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "src", "HumankindArena.CliHost", "Panels", "EmpireNativeBreakdownPanels.cs")))
                    return dir.FullName;
                dir = dir.Parent;
            }
        }
        throw new DirectoryNotFoundException("Could not locate repository root for R52 tests.");
    }

    private static EmpireCompleteHumanView BuildFullViewerView() => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = "0.6.20",
            GameId = "game-r52",
            LoadId = "load-r52",
            Turn = 6,
            SandboxFrame = 250,
            EmpireIndex = 0,
            EmpireGuid = 9001UL,
            EmpireName = "ViewerEmpire",
            NumberOfMajorEmpires = 4,
            WorldWidth = 8,
            WorldHeight = 8,
            IsAlive = true
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyNetExact = 20m,
            ResearchNetExact = 12m,
            InfluenceNetExact = 7m,
            FaithTotalExact = 5m,
            CityCap = 3,
            CityCounts = new EmpireCityCountsDto
            {
                ViewerEmpireIndex = 0,
                Turn = 6,
                SandboxFrame = 250,
                CityCount = 1,
                SettlementCount = 1
            }
        },
        Settlements = new List<SettlementCompleteState>
        {
            new()
            {
                SettlementGuid = 1001UL,
                Name = "OwnCity",
                Status = "City",
                IsCapital = true,
                Column = 1,
                Row = 1,
                TileIndex = 9,
                MainTerritoryIndex = 1,
                AttachedTerritoryIndices = new List<int> { 1 },
                Yields = new FimsDto { Food = 10f, Industry = 12f, Money = 6f, Science = 4f }
            }
        },
        Map = new MapVisionState
        {
            HexTilesIncluded = true,
            ExploredTerritories = new List<TerritoryCompleteState>
            {
                new()
                {
                    TerritoryIndex = 1,
                    Name = "HomeTerr",
                    OwnerEmpireIndex = 0,
                    SettlementGuid = 1001UL,
                    ExploredResourceDeposits = new List<ResourceDepositDto>
                    {
                        new() { TileIndex = 9, ResourceName = "Resource_Copper", OwnerEmpireIndex = 0, ExtractorStateKnown = true }
                    }
                },
                new()
                {
                    TerritoryIndex = 2,
                    Name = "FogTerr",
                    OwnerEmpireIndex = 2,
                    ExploredResourceDeposits = new List<ResourceDepositDto>
                    {
                        new() { TileIndex = 20, ResourceName = "Resource_Iron", OwnerEmpireIndex = 2, ExtractorStateKnown = false }
                    }
                }
            },
            ExploredHexTiles = new List<HexTileCompleteState>
            {
                new() { TileIndex = 9, Column = 1, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible" },
                new() { TileIndex = 20, Column = 4, Row = 2, TerritoryIndex = 2, VisibilityState = "ExploredFogged" }
            }
        },
        EventsAndNotifications = new EventsAndNotificationsState
        {
            HasPendingNarrativeChoice = true,
            NarrativeListComplete = true,
            PendingNarrativeEvents = new List<NarrativeEventDto>
            {
                new()
                {
                    EventGuid = 777UL,
                    DefinitionName = "NarrativeEvent_Test",
                    TriggerTurn = 6,
                    ViewerEmpireIndex = 0,
                    ObservedAtTurn = 6,
                    ObservedLoadId = "load-r52",
                    Choices = new List<NarrativeChoiceDto>
                    {
                        new() { ChoiceIndex = 0, IsAvailable = true, FailureFlags = "None", Effects = new List<NarrativeEffectDto>() }
                    }
                }
            }
        },
        CultureAndCivics = new CultureAndCivicsState
        {
            OsmosisListComplete = true,
            ActiveOsmosisEvents = new List<CulturalOsmosisDto>
            {
                new()
                {
                    PlayerEventId = "osmosis:offer42",
                    OsmosisType = "TechnologyForSale",
                    Receiver = 0
                },
                new()
                {
                    PlayerEventId = "osmosis:foreign99",
                    OsmosisType = "TechnologyForSale",
                    Receiver = 2
                }
            }
        },
        Religion = new ReligionCompleteState
        {
            KnownReligions = new List<ReligionSummaryDto>
            {
                new() { ReligionIndex = 1, Name = "TestFaith" }
            }
        },
        Diplomacy = new DiplomacyCompleteState
        {
            KnownMinorFactions = new List<MinorFactionRelationDto>
            {
                new() { MinorEmpireIndex = 10, Name = "OwnKnownMinor" }
            }
        },
        Technology = new TechnologyCompleteState()
    };

    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        run("R52-1: AuditedNativeRequests covers all 31 R52 Requests + RequestPropertyBreakdownEvaluation and each exists in Bridge", () =>
        {
            var entries = EmpireNativeBreakdownPanels.AuditedNativeRequests;
            var names = entries.Select(e => e.NativeRequestType).ToList();
            Assert(names.Distinct(StringComparer.Ordinal).Count() == names.Count,
                "AuditedNativeRequests must not contain duplicate NativeRequestType entries.");
            Assert(names.Count == 32,
                $"Expected 32 audited entries (31 R52 + RequestPropertyBreakdownEvaluation), got {names.Count}.");

            foreach (string required in Required31Requests)
                Assert(names.Contains(required, StringComparer.Ordinal), $"Missing audited request: {required}");
            Assert(names.Contains("RequestPropertyBreakdownEvaluation", StringComparer.Ordinal),
                "Missing RequestPropertyBreakdownEvaluation in AuditedNativeRequests.");

            string root = FindRepoRoot();
            string bridgeDir = Path.Combine(root, "src", "HumankindLLMBridge");
            string allBridgeSource = string.Join("\n",
                Directory.GetFiles(bridgeDir, "*.cs", SearchOption.AllDirectories)
                    .Select(File.ReadAllText));

            foreach (var entry in entries)
            {
                Assert(allBridgeSource.Contains($"new {entry.NativeRequestType}", StringComparison.Ordinal) ||
                       allBridgeSource.Contains($"typeof({entry.NativeRequestType})", StringComparison.Ordinal),
                    $"Audited request {entry.NativeRequestType} must be constructed or evaluated in HumankindLLMBridge.");
                Assert(!string.IsNullOrWhiteSpace(entry.SelectorTemplate) &&
                       !string.IsNullOrWhiteSpace(entry.PanelTab) &&
                       !string.IsNullOrWhiteSpace(entry.ScopeRule),
                    $"Audited entry {entry.NativeRequestType} must have non-empty selector/tab/scope metadata.");
            }
        });

        run("R52-2: Every interactive native Request selector parses in Orchestrator (including newly wired trade/wonders/property_breakdown)", () =>
        {
            (string Tab, string Selector, string ExpectedKind)[] empireCases =
            {
                ("cities", "1001:outputs:Food:Industry:1", EmpirePreviewChecks.SettlementOutputsKind),
                ("cities", "merge_liberate", EmpirePreviewChecks.CityMergeLiberateKind),
                ("cities", "1001:merge_liberate", EmpirePreviewChecks.CityMergeLiberateKind),
                ("cities", "1001:prereqs:Extension_Test", EmpirePreviewChecks.ConstructiblePrereqsKind),
                ("cities", "1001:terraformation:Terra_Test", EmpirePreviewChecks.TerraformationKind),
                ("cities", "1001:district_props:3001", EmpirePreviewChecks.DistrictPropertiesKind),
                ("cities", "1001:district_fail:Extension_Test:9,10", EmpirePreviewChecks.DistrictFailuresKind),
                ("cities", "property_breakdown:1001:PublicOrderTarget", EmpirePreviewChecks.PropertyBreakdownKind),
                ("cities", "status_fx:1001", EmpirePreviewChecks.StatusEffectsKind),
                ("empire", "property_breakdown:9001:MoneyNet", EmpirePreviewChecks.PropertyBreakdownKind),
                ("empire", "status_fx:9001", EmpirePreviewChecks.StatusEffectsKind),
                ("economy", "property_breakdown:9001:InfluenceNet", EmpirePreviewChecks.PropertyBreakdownKind),
                ("economy", "deposit:9", EmpirePreviewChecks.DepositExtractionKind),
                ("economy", "trade_node:1", EmpirePreviewChecks.TradeRoadsKind),
                ("trade", "trade_node:1", EmpirePreviewChecks.TradeRoadsKind),
                ("wonders", "project_cost:NationalProject_Test:1001", EmpirePreviewChecks.NationalProjectCostKind),
                ("projects", "project_cost:NationalProject_Test:1001", EmpirePreviewChecks.NationalProjectCostKind),
                ("events", "narrative:777:0", EmpirePreviewChecks.NarrativeEventKind),
                ("events", "osmosis:offer42", EmpirePreviewChecks.CulturalOsmosisKind),
                ("religion", "details:1", EmpirePreviewChecks.FaithReligionKind),
                ("religion", "details:1:city:1001", EmpirePreviewChecks.FaithReligionKind),
                ("religion", "details:1:territory:1", EmpirePreviewChecks.FaithReligionKind),
                ("cultures", "legacy_current", EmpirePreviewChecks.CurrentLegacyKind),
                ("diplomacy", "1:sphere", EmpirePreviewChecks.SphereMinorKind),
                ("diplomacy", "minor:10:relation", EmpirePreviewChecks.SphereMinorKind),
                ("diplomacy", "minor:10:tendency:Axis_Order", EmpirePreviewChecks.MinorTendencyKind),
                ("diplomacy", "minor:10:treaty:NonAggression", EmpirePreviewChecks.MinorTreatyEffectsKind)
            };

            foreach (var (tab, selector, expectedKind) in empireCases)
            {
                Assert(LiveEmpirePreviewPanel.TryParseSelector(tab, selector, out var req) &&
                       req != null && req.Kind == expectedKind,
                    $"LiveEmpirePreviewPanel failed to parse ({tab}, {selector}) as {expectedKind}.");
            }

            (string Tab, string Selector, string ExpectedKind)[] extraCases =
            {
                ("cities", "unlock_fail:Extension_Test:1001", NativeExtrasChecks.ConstructibleUnlockKind),
                ("research", "unlock_fail:Extension_Test", NativeExtrasChecks.ConstructibleUnlockKind),
                ("wonders", "unlock_fail:ArtificialWonder_Test", NativeExtrasChecks.ConstructibleUnlockKind),
                ("projects", "unlock_fail:NationalProject_Test:1001", NativeExtrasChecks.ConstructibleUnlockKind),
                ("diplomacy", "ability_fx:Trade:1", NativeExtrasChecks.DiplomaticAbilityKind)
            };
            foreach (var (tab, selector, expectedKind) in extraCases)
            {
                Assert(LiveLateTelemetryPanel.TryParseExtraPreview(tab, selector, out var req) &&
                       req != null && req.Kind == expectedKind,
                    $"LiveLateTelemetryPanel failed to parse ({tab}, {selector}) as {expectedKind}.");
            }

            Assert(LiveDiplomacyDetailsPanel.TryParseSelector("1:morale", out int partner, out string diploKind) &&
                   partner == 1 && diploKind == WarDiplomacyDetailChecks.MoraleKind,
                "LiveDiplomacyDetailsPanel must parse 1:morale.");
        });

        run("R52-3: All relevant view_panel headers expose discoverable native preview targetIds without leaking foreign IDs", () =>
        {
            var view = BuildFullViewerView();

            string citiesIdx = EnginePanelInspector.SettlementIndex(view);
            Assert(citiesIdx.Contains("merge_liberate", StringComparison.Ordinal) &&
                   citiesIdx.Contains("unlock_fail:<Def>", StringComparison.Ordinal) &&
                   citiesIdx.Contains("property_breakdown:<cityId>:<Prop>", StringComparison.Ordinal) &&
                   citiesIdx.Contains("property_breakdown:9001:<Prop>", StringComparison.Ordinal),
                $"cities index missing native preview pointers:\n{citiesIdx}");

            string singleCity = EnginePanelInspector.InspectPanel(view, "cities", "1001");
            foreach (string token in new[] { "merge_liberate", "1001:outputs:", "1001:prereqs:", "unlock_fail:<Def>[:1001]", "1001:district_xy:", "1001:district_fail:", "1001:district_props:", "1001:fortification:", "1001:terraformation:", "property_breakdown:1001:<Prop>", "status_fx:" })
                Assert(singleCity.Contains(token, StringComparison.Ordinal), $"single city panel missing '{token}':\n{singleCity}");

            string economy = EnginePanelInspector.InspectPanel(view, "economy", null);
            foreach (string token in new[] { "property_breakdown:9001:<Prop>", "prop:list", "deposit:<tileIdx>", "trade_node:<terrIdx>", "resource:<ResourceId>", "rules:pollution" })
                Assert(economy.Contains(token, StringComparison.Ordinal), $"economy panel missing '{token}':\n{economy}");

            string empire = EnginePanelInspector.InspectPanel(view, "empire", null);
            Assert(empire.Contains("property_breakdown:9001:<Prop>", StringComparison.Ordinal) &&
                   empire.Contains("status_fx:<entityGuid>", StringComparison.Ordinal),
                $"empire panel missing native preview pointers:\n{empire}");

            string trade = EnginePanelInspector.InspectPanel(view, "trade", null);
            Assert(trade.Contains("trade_node:<terrIdx>", StringComparison.Ordinal) &&
                   trade.Contains("deposit:<tileIdx>", StringComparison.Ordinal),
                $"trade panel missing trade_node/deposit pointers:\n{trade}");

            string eventsPanel = EnginePanelInspector.InspectPanel(view, "events", null);
            Assert(eventsPanel.Contains("narrative:777[:<choiceIdx>]", StringComparison.Ordinal) &&
                   eventsPanel.Contains("osmosis:offer42", StringComparison.Ordinal) &&
                   !eventsPanel.Contains("foreign99", StringComparison.Ordinal),
                $"events panel must expose own event/osmosis IDs and never leak foreign offers:\n{eventsPanel}");

            string wondersPanel = EnginePanelInspector.InspectPanel(view, "wonders", null);
            Assert(wondersPanel.Contains("project_cost:<Def>[:<cityId>]", StringComparison.Ordinal) &&
                   wondersPanel.Contains("unlock_fail:<Def>[:<cityId>]", StringComparison.Ordinal) &&
                   wondersPanel.Contains("map_city(", StringComparison.Ordinal),
                $"wonders panel missing native preview pointers:\n{wondersPanel}");

            string religionPanel = EnginePanelInspector.InspectPanel(view, "religion", null);
            Assert(religionPanel.Contains("details:<religionId>:city:<cityId>", StringComparison.Ordinal) &&
                   religionPanel.Contains("details:<religionId>:territory:<terrIdx>", StringComparison.Ordinal),
                $"religion panel missing faith breakdown pointers:\n{religionPanel}");

            string researchPanel = EnginePanelInspector.InspectPanel(view, "research", null);
            Assert(researchPanel.Contains("unlock_fail:<Def>[:<cityId>]", StringComparison.Ordinal),
                $"research panel missing unlock_fail pointer:\n{researchPanel}");

            string rulesPolOffline = CurrentRulesPanel.Format(view, null, null, "pollution");
            Assert(rulesPolOffline.Contains("economy\", targetId=\"climate\"", StringComparison.Ordinal) &&
                   rulesPolOffline.Contains("cities\", targetId=\"<cityId>:overview\"", StringComparison.Ordinal),
                $"rules:pollution offline view missing live pollution cross-links:\n{rulesPolOffline}");

            var rulesSnap = new MatchRulesSnapshotDto
            {
                GameId = "game-r52",
                LoadId = "load-r52",
                ExtractedTurn = 6,
                SandboxFrame = 250,
                PollutionAndClimate = new PollutionAndClimateRulesDto { PollutionDefinitionName = "Pollution_Test" }
            };
            string rulesPolLive = CurrentRulesPanel.Format(view, rulesSnap, null, "pollution");
            Assert(rulesPolLive.Contains("economy\", targetId=\"climate\"", StringComparison.Ordinal) &&
                   rulesPolLive.Contains("cities\", targetId=\"<cityId>:overview\"", StringComparison.Ordinal),
                $"rules:pollution live view missing live pollution cross-links:\n{rulesPolLive}");

            Assert(DiplomaticTargets.StaticFilters.Contains("ability_fx:", StringComparison.Ordinal) &&
                   DiplomaticTargets.StaticFilters.Contains("minor:<minorId>:relation|tendency:<axis>|treaty:<name>", StringComparison.Ordinal),
                $"DiplomaticTargets.StaticFilters missing expected diplomacy preview pointers: {DiplomaticTargets.StaticFilters}");
        });

        run("R52-4: Strict seat, ownership, and FoW isolation holds across newly exposed/audited native requests", () =>
        {
            var view = BuildFullViewerView();
            NativeEmpireQueryRequest BaseReq(string kind) => new()
            {
                Viewer = 0, GameId = "game-r52", LoadId = "load-r52", Turn = 6, Kind = kind
            };

            var ownDep = BaseReq(EmpirePreviewChecks.DepositExtractionKind);
            ownDep.TileIndex = 9;
            var fogDep = BaseReq(EmpirePreviewChecks.DepositExtractionKind);
            fogDep.TileIndex = 20;
            Assert(EmpirePreviewChecks.CanQuery(view, ownDep), "Own live-visible deposit must be allowed.");
            Assert(!EmpirePreviewChecks.CanQuery(view, fogDep), "Foreign fogged deposit must fail closed.");

            var ownNode = BaseReq(EmpirePreviewChecks.TradeRoadsKind);
            ownNode.TerritoryIndex = 1;
            var fogNode = BaseReq(EmpirePreviewChecks.TradeRoadsKind);
            fogNode.TerritoryIndex = 2;
            Assert(EmpirePreviewChecks.CanQuery(view, ownNode), "Own territory trade node must be allowed.");
            Assert(!EmpirePreviewChecks.CanQuery(view, fogNode), "Foreign fogged territory trade node must fail closed.");

            var ownOsm = BaseReq(EmpirePreviewChecks.CulturalOsmosisKind);
            ownOsm.OsmosisEventId = "osmosis:offer42";
            var foreignOsm = BaseReq(EmpirePreviewChecks.CulturalOsmosisKind);
            foreignOsm.OsmosisEventId = "osmosis:foreign99";
            Assert(EmpirePreviewChecks.CanQuery(view, ownOsm), "Own osmosis offer must be allowed.");
            Assert(!EmpirePreviewChecks.CanQuery(view, foreignOsm), "Foreign osmosis offer must fail closed.");

            var ownNarrative = BaseReq(EmpirePreviewChecks.NarrativeEventKind);
            ownNarrative.NarrativeEventGuid = 777UL;
            ownNarrative.ChoiceIndex = 0;
            var foreignNarrative = BaseReq(EmpirePreviewChecks.NarrativeEventKind);
            foreignNarrative.NarrativeEventGuid = 888UL;
            Assert(EmpirePreviewChecks.CanQuery(view, ownNarrative), "Own narrative event must be allowed.");
            Assert(!EmpirePreviewChecks.CanQuery(view, foreignNarrative), "Foreign narrative event must fail closed.");

            var ownFaith = BaseReq(EmpirePreviewChecks.FaithReligionKind);
            ownFaith.ReligionIndex = 1;
            ownFaith.SettlementGuid = 1001UL;
            var foreignFaith = BaseReq(EmpirePreviewChecks.FaithReligionKind);
            foreignFaith.ReligionIndex = 1;
            foreignFaith.SettlementGuid = 2002UL;
            Assert(EmpirePreviewChecks.CanQuery(view, ownFaith), "Known religion + own city must be allowed.");
            Assert(!EmpirePreviewChecks.CanQuery(view, foreignFaith), "Known religion + foreign city must fail closed.");

            var ownMinor = BaseReq(EmpirePreviewChecks.SphereMinorKind);
            ownMinor.MinorEmpireIndex = 10;
            var unknownMinor = BaseReq(EmpirePreviewChecks.SphereMinorKind);
            unknownMinor.MinorEmpireIndex = 99;
            Assert(EmpirePreviewChecks.CanQuery(view, ownMinor), "Known minor must be allowed.");
            Assert(!EmpirePreviewChecks.CanQuery(view, unknownMinor), "Unknown minor must fail closed.");

            var foreignUnlock = new NativeExtraQueryRequest
            {
                Viewer = 0, GameId = "game-r52", LoadId = "load-r52", Turn = 6,
                Kind = NativeExtrasChecks.ConstructibleUnlockKind,
                ConstructibleName = "Extension_Test",
                SettlementGuid = 2002UL
            };
            Assert(!NativeExtrasChecks.CanQuery(view, foreignUnlock), "unlock_fail on foreign city must fail closed.");
        });

        run("R52-5: Modified and added files respect <=1000 line limits and existing per-file caps", () =>
        {
            string root = FindRepoRoot();
            (string Rel, int MaxLines)[] caps =
            {
                ("src/HumankindArena.CliHost/Panels/EmpireNativeBreakdownPanels.cs", 800),
                ("src/HumankindArena.Orchestrator/Tests/R50PropertyBreakdownProofTests.cs", 1000),
                ("src/HumankindArena.Orchestrator/Tests/R52EconomySocietyDiplomacyRequestWiringTests.cs", 1000),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Extended.cs", 900),
                ("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs", 960),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 970),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 970),
                ("src/HumankindArena.CliHost/Panels/WondersAndDeedsPanels.cs", 970),
                ("src/HumankindArena.CliHost/Panels/ReligionAndCivicsPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/EmpireAndNotificationPanels.cs", 980),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 950),
                ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/LiveLateTelemetryPanel.cs", 980)
            };
            foreach (var (rel, max) in caps)
            {
                int lines = File.ReadAllLines(Path.Combine(root, rel)).Length;
                Assert(lines <= max, $"{rel} has {lines} lines, exceeding cap {max}.");
            }
        });
    }
}
