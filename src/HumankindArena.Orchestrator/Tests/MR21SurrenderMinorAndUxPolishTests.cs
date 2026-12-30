using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-21 Beta verification suite:
/// - CurrentRulesPanel.Sections (&lt;= 890L) aligns Territory shared-status note with [ACTIVE: N own terr]
///   while preserving Atmosphere [CURRENT].
/// - TradeNetworkPanel replaces hardcoded TradeRoads=0 with seat-scoped live counts (or neutral N)
///   and cross-references DiplomaticParameter=65 (B1; detailed in diplomacy tab).
/// - SurrenderBalance &amp; SurrenderReadout clearly decode 4096/8192/16384/32768 without leaking private draft data.
/// - Minor lifecycle rule line notes TradeResourceLifeGainRPN and
///   Ceiling(AddedLifeTimeInTurnsForNewPatronnage * DefaultGameSpeedMultiplier) only when settled minors render.
/// </summary>
public static class MR21SurrenderMinorAndUxPolishTests
{
    public static void Register(Action<string, Action> run)
    {
        run("MR21-Beta-1: CurrentRulesPanel.Sections stays <= 890L and aligns Territory shared-status note with [ACTIVE: N own terr]", () =>
        {
            string repo = FindRepoRoot();
            string sectionsPath = Path.Combine(repo, "src", "HumankindArena.CliHost", "Panels", "CurrentRulesPanel.Sections.cs");
            byte[] rawBytes = File.ReadAllBytes(sectionsPath);
            Assert(!rawBytes.Contains((byte)'\r'), "CurrentRulesPanel.Sections.cs must preserve pure LF endings.");
            string[] lines = Encoding.UTF8.GetString(rawBytes).TrimEnd('\n').Split('\n');
            Assert(lines.Length <= 890, $"CurrentRulesPanel.Sections.cs has {lines.Length} lines (limit <= 890).");

            var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 210, frame: 750);
            view.Map.ExploredTerritories.AddRange(new[]
            {
                new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 0 },
                new TerritoryCompleteState { TerritoryIndex = 2, OwnerEmpireIndex = 1 }
            });
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 210, SandboxFrame = 750,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    AtmospherePollutionLevel = 1,
                    NextAtmospherePollutionThresholdExact = 30000m
                },
                ReligionBarriersAndTerritories = new ReligionBarriersAndTerritoriesDto
                {
                    TerritoryFaithDetails = new List<TerritoryFaithDetailDto>
                    {
                        new() { TerritoryIndex = 1, LivePollutionLevel = 0 },
                        new() { TerritoryIndex = 2, LivePollutionLevel = 1 }
                    }
                }
            };
            var rules = new MatchRulesSnapshotDto
            {
                GameId = view.Meta.GameId, LoadId = view.Meta.LoadId, ExtractedTurn = 210, SandboxFrame = 750,
                PollutionAndClimate = new PollutionAndClimateRulesDto
                {
                    PollutionDefinitionName = "PollutionDefinition_Standard", IsPollutionDisabled = false,
                    WorldSizeFactorExact = 1.5m, MajorEmpireCount = 4,
                    AtmosphereTiers = new List<PollutionTierRuleDto>
                    {
                        new() { LevelIndex = 0, BaseThresholdExact = 3333m, EffectiveThresholdExact = 5000m, StatusName = "Status_Atmo_L0", LocalizedStatusName = "Polluted" },
                        new() { LevelIndex = 1, BaseThresholdExact = 6667m, EffectiveThresholdExact = 10000m, StatusName = "Status_Atmo_L1", LocalizedStatusName = "Polluted" }
                    },
                    TerritoryTiers = new List<PollutionTierRuleDto>
                    {
                        new() { LevelIndex = 0, BaseThresholdExact = 10m, EffectiveThresholdExact = 10m, StatusName = "Status_Terr_L0", LocalizedStatusName = "Polluted" },
                        new() { LevelIndex = 1, BaseThresholdExact = 30m, EffectiveThresholdExact = 30m, StatusName = "Status_Terr_L1", LocalizedStatusName = "Polluted" }
                    }
                }
            };

            string panel = CurrentRulesPanel.Format(view, rules, null, "pollution");
            int atmoIdx = panel.IndexOf("### Atmosphere Pollution Tiers", StringComparison.Ordinal);
            int terrIdx = panel.IndexOf("### Territory Pollution Tiers", StringComparison.Ordinal);
            Assert(atmoIdx >= 0 && terrIdx > atmoIdx, $"Missing pollution tier headings:\n{panel}");

            string atmoSection = panel[atmoIdx..terrIdx];
            string terrSection = panel[terrIdx..];
            Assert(atmoSection.Contains("Level 1 [CURRENT]:", StringComparison.Ordinal) &&
                   atmoSection.Contains("the active tier is marked [CURRENT].", StringComparison.Ordinal),
                $"Atmosphere section must preserve [CURRENT] wording:\n{atmoSection}");
            Assert(terrSection.Contains("Level 0 [ACTIVE: 1 own terr]:", StringComparison.Ordinal) &&
                   terrSection.Contains("active tiers are marked [ACTIVE: N own terr].", StringComparison.Ordinal) &&
                   !terrSection.Contains("marked [CURRENT]", StringComparison.Ordinal) &&
                   !terrSection.Contains("Level 1 [ACTIVE:", StringComparison.Ordinal),
                $"Territory section must align note to [ACTIVE: N own terr] and ignore foreign Terr#2:\n{terrSection}");
        });

        run("MR21-Beta-2: TradeNetworkPanel uses live TradeRoads count (or neutral N), enforces seat isolation, and cross-refs DiplomaticParameter=65", () =>
        {
            var view = BuildTradeView(upkeepExact: 8m, ownedTradeRoads: 5);
            string targeted5 = EnginePanelInspector.InspectPanel(view, "trade", "1");
            Assert(targeted5.Contains("`TradeRoads=5`", StringComparison.Ordinal) &&
                   !targeted5.Contains("`TradeRoads=0`", StringComparison.Ordinal) &&
                   targeted5.Contains("`DiplomaticParameter=65` (B1; detailed in `diplomacy` tab)", StringComparison.Ordinal),
                $"Trade panel with live TradeRoads=5 must not show TradeRoads=0 and must cross-ref DiplomaticParameter=65:\n{targeted5}");

            string all5 = EnginePanelInspector.InspectPanel(view, "trade", null);
            Assert(all5.Contains("`TradeRoads=5`", StringComparison.Ordinal) &&
                   !all5.Contains("`TradeRoads=0`", StringComparison.Ordinal),
                $"Untargeted trade panel with single known partner TradeRoads=5 must show TradeRoads=5:\n{all5}");

            // Explicit zero shows live TradeRoads=0 accurately.
            view.Diplomacy.MajorRelations[0].ViewerAccess!.OwnedTradeRoadsCount = 0;
            string targeted0 = EnginePanelInspector.InspectPanel(view, "trade", "1");
            Assert(targeted0.Contains("`TradeRoads=0`", StringComparison.Ordinal),
                $"Live TradeRoads=0 must render TradeRoads=0:\n{targeted0}");

            // Missing / null / wrong-seat ViewerAccess fails closed to neutral TradeRoads=N (never fake 0).
            view.Diplomacy.MajorRelations[0].ViewerAccess = null;
            Assert(EnginePanelInspector.InspectPanel(view, "trade", "1").Contains("`TradeRoads=N`", StringComparison.Ordinal),
                "Null ViewerAccess must emit neutral TradeRoads=N rather than hardcoded TradeRoads=0.");

            view.Diplomacy.MajorRelations[0].ViewerAccess = new EmbassyAccessDto
            {
                ViewerEmpireIndex = 2, PartnerEmpireIndex = 1, OwnedTradeRoadsCount = 9
            };
            string wrongSeat = EnginePanelInspector.InspectPanel(view, "trade", "1");
            Assert(wrongSeat.Contains("`TradeRoads=N`", StringComparison.Ordinal) &&
                   !wrongSeat.Contains("`TradeRoads=9`", StringComparison.Ordinal),
                $"Foreign ViewerAccess must not leak OwnedTradeRoadsCount:\n{wrongSeat}");

            // Multi-partner live counts render E1:5/E2:2 while ignoring unmet E3.
            view.Diplomacy.MajorRelations[0].ViewerAccess = new EmbassyAccessDto
            {
                ViewerEmpireIndex = 0, PartnerEmpireIndex = 1, OwnedTradeRoadsCount = 5
            };
            view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace",
                ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 2, OwnedTradeRoadsCount = 2 }
            });
            view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 3, OtherIsAlive = true, DiplomaticState = "Peace",
                ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 3, OwnedTradeRoadsCount = 8 }
            });
            string multi = EnginePanelInspector.InspectPanel(view, "trade", null);
            Assert(multi.Contains("`TradeRoads=E1:5/E2:2`", StringComparison.Ordinal) &&
                   !multi.Contains("E3:8", StringComparison.Ordinal),
                $"Multi-partner trade panel must show only known partners' TradeRoads:\n{multi}");

            // Domestic internal view stays clean.
            string internalPanel = EnginePanelInspector.InspectPanel(view, "trade", "internal");
            Assert(!internalPanel.Contains("DiplomaticParameter=65", StringComparison.Ordinal) &&
                   !internalPanel.Contains("TradeRoads=", StringComparison.Ordinal),
                $"trade:internal must not emit external legend:\n{internalPanel}");
        });

        run("MR21-Beta-3: SurrenderBalance and SurrenderReadout clearly decode 4096/8192/16384/32768 without leaking private draft data", () =>
        {
            Assert(SurrenderBalance.FormatStateFlagHintSuffix("None") == string.Empty &&
                   SurrenderBalance.FormatStateFlagHintSuffix(null) == string.Empty &&
                   SurrenderBalance.FormatStateFlagHintSuffix("NotEnoughWarScore") == string.Empty &&
                   SurrenderBalance.FormatStateFlagHintSuffix("BetterPropositionPossible") == " [4096: native validator indicates a better proposition is possible]" &&
                   SurrenderBalance.FormatStateFlagHintSuffix("WrongOnGoingSurrenderState") == " [8192: another surrender step is active]" &&
                   SurrenderBalance.FormatStateFlagHintSuffix("WrongForceOtherToSurrenderState") == " [16384: forced-surrender state mismatch or pending proposition]" &&
                   SurrenderBalance.FormatStateFlagHintSuffix("WrongSurrenderToOtherState") == " [32768: voluntary-surrender editor state mismatch]" &&
                   SurrenderBalance.FormatStateFlagHintSuffix("8192 | 32768") == " [8192: another surrender step is active; 32768: voluntary-surrender editor state mismatch]",
                "FormatStateFlagHintSuffix must decode 4096/8192/16384/32768 cleanly and stay empty otherwise.");

            var view4096 = BuildForceDraftView(
                winnerWarScore: 50m, includedDemandCost: 20m, includedTerritoriesCost: 24m,
                submitFlags: "BetterPropositionPossible",
                territoryFlags: "WrongOnGoingSurrenderState",
                submissionFlags: "WrongForceOtherToSurrenderState");
            string panel4096 = EnginePanelInspector.InspectPanel(view4096, "diplomacy", "2");
            Assert(panel4096.Contains("BetterPropositionPossible [4096]", StringComparison.Ordinal) &&
                   panel4096.Contains("[ClientEstimate]", StringComparison.Ordinal) &&
                   !panel4096.Contains("<= 5 required", StringComparison.Ordinal) &&
                   panel4096.Contains("WrongOnGoingSurrenderState [8192: another surrender step is active]", StringComparison.Ordinal) &&
                   panel4096.Contains("Flags=`WrongForceOtherToSurrenderState` [16384: forced-surrender state mismatch or pending proposition]", StringComparison.Ordinal) &&
                   !panel4096.Contains("submit=true", StringComparison.Ordinal),
                $"SurrenderReadout must decode 4096/8192/16384 cleanly:\n{panel4096}");

            var viewState = BuildForceDraftView(
                winnerWarScore: 50m, includedDemandCost: 25m, includedTerritoriesCost: 20m,
                submitFlags: "WrongOnGoingSurrenderState, WrongForceOtherToSurrenderState, WrongSurrenderToOtherState");
            string draftState = SurrenderBalance.DraftStatus(viewState, viewState.Diplomacy.SurrenderPropositions[0]);
            Assert(draftState.Contains("8192: another surrender step is active", StringComparison.Ordinal) &&
                   draftState.Contains("16384: forced-surrender state mismatch or pending proposition", StringComparison.Ordinal) &&
                   draftState.Contains("32768: voluntary-surrender editor state mismatch", StringComparison.Ordinal) &&
                   !draftState.Contains("submit=true", StringComparison.Ordinal),
                $"DraftStatus must decode 8192/16384/32768 flags without leaking submit=true:\n{draftState}");

            // Pure arithmetic [ClientEstimate] FormatBalanceEcho contract (zero flag synthesis) & counterparty private draft remains hidden.
            Assert(SurrenderBalance.FormatBalanceEcho(view4096.Diplomacy.SurrenderPropositions[0]) ==
                   "WarScoreBalance=44/50 (unused=6) [ClientEstimate]",
                "FormatBalanceEcho must emit pure [ClientEstimate] totals without synthesized flag.");
            viewState.Diplomacy.SurrenderPropositions[0].EmpireToFill = 2;
            Assert(SurrenderBalance.DraftStatus(viewState, viewState.Diplomacy.SurrenderPropositions[0]).Length == 0,
                "Counterparty private draft must stay hidden.");
        });

        run("MR21-Beta-4: Minor life-extension formula note renders only with settled minors and edited files obey line/LF/hygiene rules", () =>
        {
            string line = EnginePanelInspector.FormatMinorLifecycleRuleLine();
            Assert(line.Contains("TradeResourceLifeGainRPN", StringComparison.Ordinal) &&
                   line.Contains("Ceiling(AddedLifeTimeInTurnsForNewPatronnage * DefaultGameSpeedMultiplier)", StringComparison.Ordinal) &&
                   line.Contains("extends `RemainingLife`", StringComparison.Ordinal),
                $"Lifecycle line missing life-extension formulas: {line}");

            // 0 minors -> omitted.
            var emptyView = BuildBaseView(seat: 0, width: 20, height: 10, turn: 120, frame: 300);
            Assert(!EnginePanelInspector.InspectPanel(emptyView, "minors", null).Contains("TradeResourceLifeGainRPN", StringComparison.Ordinal) &&
                   !EnginePanelInspector.InspectPanel(emptyView, "diplomacy", null).Contains("TradeResourceLifeGainRPN", StringComparison.Ordinal),
                "Panels with 0 minors must not emit minor life-extension rule line.");

            // Cityless rebels only -> omitted.
            var rebelView = BuildBaseView(seat: 0, width: 20, height: 10, turn: 120, frame: 300);
            rebelView.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 8, Name = "Rebels", IsPeaceful = false, PatronizeFailures = "NoCity"
            });
            Assert(!EnginePanelInspector.InspectPanel(rebelView, "minors", null).Contains("TradeResourceLifeGainRPN", StringComparison.Ordinal) &&
                   !EnginePanelInspector.InspectPanel(rebelView, "diplomacy", null).Contains("TradeResourceLifeGainRPN", StringComparison.Ordinal),
                "Cityless-rebel-only panels must not emit minor life-extension rule line.");

            // Settled minor -> included in both minors and diplomacy without leaking foreign minor state.
            var settledView = BuildBaseView(seat: 0, width: 20, height: 10, turn: 120, frame: 300);
            settledView.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5, Name = "Minoans", IsPeaceful = true,
                Status = "Zenith", RemainingLifeTurns = 24, TerritoryIndices = new List<int> { 12 },
                PatronizeFailures = "None", CurrentPermission = "OpenContact"
            });
            string minorsPanel = EnginePanelInspector.InspectPanel(settledView, "minors", null);
            string dipPanel = EnginePanelInspector.InspectPanel(settledView, "diplomacy", null);
            Assert(minorsPanel.Contains("TradeResourceLifeGainRPN", StringComparison.Ordinal) &&
                   minorsPanel.Contains("Ceiling(AddedLifeTimeInTurnsForNewPatronnage * DefaultGameSpeedMultiplier)", StringComparison.Ordinal) &&
                   dipPanel.Contains("TradeResourceLifeGainRPN", StringComparison.Ordinal) &&
                   dipPanel.Contains("Ceiling(AddedLifeTimeInTurnsForNewPatronnage * DefaultGameSpeedMultiplier)", StringComparison.Ordinal),
                "Settled minor panels must emit minor life-extension formula note.");

            // File hygiene: <= line caps, pure LF, no LocalEmpire/EffectMapper in CliHost edits.
            string repo = FindRepoRoot();
            var checks = new (string RelPath, int MaxLines, bool CheckHygiene)[]
            {
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890, true),
                ("src/HumankindArena.CliHost/Panels/TradeNetworkPanel.cs", 1000, true),
                ("src/HumankindArena.CliHost/Panels/SurrenderBalance.cs", 1000, true),
                ("src/HumankindArena.CliHost/Panels/SurrenderReadout.cs", 1000, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 1000, true),
                ("src/HumankindArena.Orchestrator/Tests/MR21SurrenderMinorAndUxPolishTests.cs", 1000, false)
            };
            foreach (var (rel, maxLines, checkHygiene) in checks)
            {
                string full = Path.Combine(repo, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!bytes.Contains((byte)'\r'), $"{rel} must preserve pure LF line endings.");
                int lineCount = Encoding.UTF8.GetString(bytes).TrimEnd('\n').Split('\n').Length;
                Assert(lineCount > 0 && lineCount <= maxLines, $"{rel} has {lineCount} lines (limit <= {maxLines}).");
                if (checkHygiene)
                {
                    string src = Encoding.UTF8.GetString(bytes);
                    Assert(!src.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !src.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"{rel} must not reference LocalEmpire or EffectMapper.");
                }
            }
        });
    }

    private static EmpireCompleteHumanView BuildTradeView(decimal upkeepExact, int? ownedTradeRoads)
    {
        var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 180, frame: 600);
        view.Economy.Resources.Add(new EmpireResourceStateDto
        {
            Name = "Luxury11", MapResourceName = "Resource11", LocalizedName = "Salt",
            IsStrategic = false, IsDiscovered = true, HasAppeared = true,
            TotalAccessCount = 2, TotalAccessCountExact = 2m
        });
        view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 1, OtherIsAlive = true, DiplomaticState = "Peace",
            ViewerAccess = ownedTradeRoads.HasValue
                ? new EmbassyAccessDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 1, OwnedTradeRoadsCount = ownedTradeRoads }
                : null,
            ExternalTrade = new TradePartnerStateDto
            {
                RoadStatus = "Active", TradeFailureFlags = "None",
                CurrentUpkeep = (float)upkeepExact, CurrentUpkeepExact = upkeepExact,
                IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                LuxuryCatalogVisible = true, StrategicCatalogVisible = true,
                Offers = new List<TradedResourceOfferDto>
                {
                    new()
                    {
                        ResourceName = "Luxury11", ResourceType = "Resource11", LocalizedName = "Salt",
                        IsStrategic = false, AvailableCount = 3, PurchasedCount = 1, AffordableCount = 1,
                        MoneyCostExact = 100m, IncreaseTradeFailures = "None", DecreaseTradeFailures = "None"
                    }
                }
            }
        });
        return view;
    }

    private static EmpireCompleteHumanView BuildForceDraftView(
        decimal winnerWarScore,
        decimal includedDemandCost,
        decimal includedTerritoriesCost,
        string submitFlags,
        string territoryFlags = "None",
        string submissionFlags = "None")
    {
        var view = BuildBaseView(seat: 0, width: 20, height: 10, turn: 150, frame: 500);
        view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
        view.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 11, OwnerEmpireIndex = 2, Name = "Border" });
        view.Diplomacy.Demands.Add(new DemandDto
        {
            Index = 1, InitiatorEmpireIndex = 0, TargetEmpireIndex = 2, GrievanceType = "Border",
            Status = "Valid", TargetTerritoryIndex = -1, TargetGainType = "Money",
            TargetGainParamName = "100", MoneyValue = 100f, MoneyValueExact = 100m,
            GrievanceCount = 1, TurnCreated = 140
        });
        var sp = new SurrenderPropositionDto
        {
            OfferReference = new string('a', 64),
            WinnerEmpireIndex = 0, LoserEmpireIndex = 2, EmpireToFill = 0,
            EditorSlot = "ForcedOtherToSurrenderProposition", Status = "None",
            WinnerWarScoreExact = winnerWarScore, WinnerWarScore = (float)winnerWarScore,
            IncludedDemandCostExact = includedDemandCost, IncludedDemandCost = (float)includedDemandCost,
            IncludedTerritoriesCostExact = includedTerritoriesCost, IncludedTerritoriesCost = (float)includedTerritoriesCost,
            OverallDemandCostExact = includedDemandCost, OverallDemandCost = (float)includedDemandCost,
            ReceivesEdits = true, MustIncludeDemands = false, IncludedTermsComplete = true,
            MoneyRetributionIncluded = false, MoneyRetributionCount = 0, MoneyRetributionWarCostPerExact = 0m,
            SubmissionIncluded = false, SubmissionWarCostExact = 6m, SubmissionWarCost = 6f, SubmissionFailureFlags = submissionFlags,
            TerritoryTerms = new List<SurrenderTerritoryTermDto>
            {
                new() { TerritoryIndex = 11, Included = false, Connectivity = "Adjacent", WarCostExact = 6m, WarCost = 6f, FailureFlags = territoryFlags }
            },
            DemandTerms = new List<SurrenderDemandTermDto>
            {
                new() { DemandIndex = 1, Included = false, CurrentValidity = true, CurrentStatus = "Valid", GrievanceType = "Border", DemandGainType = "Money", TargetTerritoryIndex = -1, TargetGainParamName = "100", MoneyPerGrievance = 100f, MoneyPerGrievanceExact = 100m, NumberOfGrievances = 1, WarCostPerGrievance = 6f, WarCostPerGrievanceExact = 6m, ClaimCreated = 140 }
            }
        };
        view.Diplomacy.SurrenderPropositions.Add(sp);
        view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
        {
            OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "War", IsAtWar = true,
            AvailableActions = new List<DiplomaticActionOptionDto>
            {
                new() { Action = "DeclareSurrender", IsAvailable = submitFlags == "None", CanAfford = true, FailureFlags = submitFlags }
            }
        });
        return view;
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat, int width, int height, int turn, int frame) => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            EmpireIndex = seat, GameId = "mr21-beta-test", LoadId = "mr21-load",
            BridgeVersion = "0.6.20", Turn = turn, SandboxFrame = frame,
            WorldWidth = width, WorldHeight = height, NumberOfMajorEmpires = 4, IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = seat, IsSelf = true },
                new() { EmpireIndex = (seat + 1) % 4 }
            }
        },
        Map = new MapVisionState { HexTilesIncluded = true, TotalWorldTiles = width * height },
        Economy = new EconomyAndResourcesState(),
        EraAndCulture = new EraAndCultureState(),
        Religion = new ReligionCompleteState(),
        Technology = new TechnologyCompleteState(),
        CultureAndCivics = new CultureAndCivicsState(),
        WondersAndProjects = new WondersAndProjectsState(),
        Diplomacy = new DiplomacyCompleteState(),
        Military = new MilitaryCompleteState(),
        Settlements = new List<SettlementCompleteState>(),
        UnavailableSections = new List<string>()
    };

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "HumankindLLMArena.sln"))) return dir;
            string? parent = Path.GetDirectoryName(dir);
            if (parent == dir) break;
            dir = parent!;
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln from BaseDirectory.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("MR21-Beta assertion failed: " + message);
    }
}
