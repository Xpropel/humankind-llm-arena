using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Llm;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 22 Track 2 verification suite:
/// 11 real-LLM UX/data-contradiction fixes, lossless diplomacy &amp; economy panel compaction,
/// ToolOutputContinuationCompactor hardening, and 5 orchestrator long-run stability fixes.
/// </summary>
public static class Round22UxCompactionAndStability20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[]
        {
            AppContext.BaseDirectory,
            Directory.GetCurrentDirectory(),
            Path.GetDirectoryName(typeof(Round22UxCompactionAndStability20Tests).Assembly.Location) ?? string.Empty
        })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate HumankindLLMArena.sln root.");
    }

    private static EmpireCompleteHumanView BuildBaseView(int seat = 0, int turn = 240, string bridgeVersion = "0.6.20") => new()
    {
        Meta = new TurnMetaAndVictoryState
        {
            BridgeVersion = bridgeVersion, GameId = "game-r22", LoadId = "load-r22",
            Turn = turn, SandboxFrame = 4200, CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(1000),
            GameSpeedMultiplier = 1.5f, Difficulty = "Humankind", WorldWidth = 60, WorldHeight = 40, WorldWrap = true,
            EmpireIndex = seat, NumberOfMajorEmpires = 4, EmpireName = "Assyrians", IsAlive = true,
            KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = 0, EmpireName = "Assyrians", IsSelf = seat == 0, IsAlive = true },
                new() { EmpireIndex = 1, EmpireName = "Indians", IsSelf = seat == 1, IsAlive = true },
                new() { EmpireIndex = 2, EmpireName = "Brazilians", IsSelf = seat == 2, IsAlive = true },
                new() { EmpireIndex = 3, EmpireName = "Egyptians", IsSelf = seat == 3, IsAlive = true }
            }
        },
        EraAndCulture = new EraAndCultureState
        {
            CurrentEraIndex = 5, CurrentFactionName = "Civilization_Era5_Persians", CurrentFactionLocalizedName = "Persians",
            AffinityOrientation = "Builder", EraStarsEarned = 5, EraStarsRequired = 7, IsNextEraUnlocked = false, UnlockedFactionCount = 4
        },
        Economy = new EconomyAndResourcesState
        {
            MoneyStock = 5000f, MoneyStockExact = 5000m, MoneyNet = 120f, MoneyNetExact = 120m,
            InfluenceStock = 2400f, InfluenceStockExact = 2400m, InfluenceNet = 85f, InfluenceNetExact = 85m,
            CityCap = 8, CityCountingTowardCap = 5, PublicOrderCrisisThreshold = 30, PublicOrderEcstaticThreshold = 90
        },
        Diplomacy = new DiplomacyCompleteState { GrievanceViewerEmpireIndex = seat, ExpansionActive = true }
    };

    public static void Register(Action<string, Action> run)
    {
        run("R22-P0-A1: CurrentRulesPanel renders view-resident pollution, speed_endgame & eras_stars when rules==null and annotates live-Bridge sections on summary", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 240);
            view.Meta.EndGame = new EndGameStatusDto
            {
                ActiveDefinitionName = "EndGameDefinition_Standard", IsEndless = false, TurnLimit = 450,
                Conditions = new List<EndGameConditionDto>
                {
                    new() { TypeName = "TurnLimit", IsEnabled = true, TurnLimit = 300 },
                    new() { TypeName = "Pollution", IsEnabled = true },
                    new() { TypeName = "Technology", IsEnabled = true, RequiredTechnologies = new List<string> { "Technology_Era6_Fusion" } }
                }
            };
            view.Economy.PollutionEnabled = true;
            view.Economy.GlobalPollutionStockExact = 4200m; view.Economy.GlobalPollutionNetExact = 115m;
            view.Economy.GlobalEndGamePollutionThresholdExact = 25000m;
            view.Economy.EmpirePollutionStockExact = 900m; view.Economy.EmpirePollutionNetExact = 35m;
            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 240, SandboxFrame = 4200,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    TimelineDefinitionName = "TimelineDefinition_Standard", StartingEraIndex = 0, EndingEraIndex = 6, GlobalEraIndex = 5,
                    IsPollutionDisabled = false, HasWorldPollutionStarted = true, AtmospherePollutionLevel = -1,
                    AtmosphereWorldSizeFactorExact = 1.25m, NextAtmospherePollutionThresholdExact = 10000m,
                    AtmospherePollutionTiers = new List<AtmospherePollutionTierDto>
                    {
                        new() { Level = 0, LevelName = "Low", ThresholdExact = 10000m, StatusName = "Atmosphere_L0" }
                    }
                }
            };
            view.EraAndCulture.EraStars.Add(new EraStarDto { Orientation = "Builder", UnlockedLevel = 2, MaxLevel = 3, CurrentScore = 18f, NextThreshold = 24f });

            string pol = CurrentRulesPanel.Format(view, null, null, "pollution");
            Assert(pol.Contains("PollutionEnabled: yes", StringComparison.Ordinal) &&
                   pol.Contains("Stock=4200", StringComparison.Ordinal) &&
                   pol.Contains("EndGamePollutionThreshold=25000", StringComparison.Ordinal) &&
                   pol.Contains("WorldSizeFactor: 1.25", StringComparison.Ordinal) &&
                   pol.Contains("Level=None (below L0)", StringComparison.Ordinal) &&
                   pol.Contains("Level 0 (Low): effectiveThreshold=10000", StringComparison.Ordinal) &&
                   pol.Contains("unavailable", StringComparison.OrdinalIgnoreCase),
                $"Offline pollution rules section must render view-resident pollution & climate facts:\n{pol}");

            string speed = CurrentRulesPanel.Format(view, null, null, "speed_endgame");
            Assert(speed.Contains("GameSpeedMultiplier: 1.5", StringComparison.Ordinal) &&
                   speed.Contains("TurnLimit: 450", StringComparison.Ordinal) &&
                   speed.Contains("Technology_Era6_Fusion", StringComparison.Ordinal) &&
                   speed.Contains("unavailable", StringComparison.OrdinalIgnoreCase),
                $"Offline speed_endgame rules section must render view-resident speed & endgame facts:\n{speed}");

            string eras = CurrentRulesPanel.Format(view, null, null, "eras_stars");
            Assert(eras.Contains("TimelineDefinition_Standard", StringComparison.Ordinal) &&
                   eras.Contains("EndingEra: 6", StringComparison.Ordinal) &&
                   eras.Contains("Builder 2/3", StringComparison.Ordinal) &&
                   eras.Contains("unavailable", StringComparison.OrdinalIgnoreCase),
                $"Offline eras_stars rules section must render view-resident timeline & era stars:\n{eras}");

            string summary = CurrentRulesPanel.Format(view, null, null, "summary");
            Assert(summary.Contains("require live Bridge connection", StringComparison.Ordinal) &&
                   summary.Contains("`speed_endgame`, `eras_stars`, `pollution`", StringComparison.Ordinal),
                $"Offline summary must annotate which sections need a live Bridge connection:\n{summary}");
        });

        run("R22-P1-A2: FormatEmpireFaithSummary sums LiveMeasures.SumOfFaithInSettlementExact and compares city fields separately from the shown district rows", () =>
        {
            var view = BuildBaseView();
            view.Economy.FaithTotal = 62f;
            view.Economy.FaithTotalExact = 62m;
            view.Settlements = new List<SettlementCompleteState>
            {
                new()
                {
                    SettlementGuid = 101UL, Name = "Sidon", Status = "City",
                    Yields = new FimsDto { Faith = 58f },
                    LiveMeasures = new SettlementLiveMeasuresDto { SumOfFaithInSettlementExact = 46m, SumOfFaithInSettlement = 46f }
                },
                new()
                {
                    SettlementGuid = 102UL, Name = "Tyre", Status = "City",
                    Yields = new FimsDto { Faith = 13f },
                    LiveMeasures = new SettlementLiveMeasuresDto { SumOfFaithInSettlementExact = 16m, SumOfFaithInSettlement = 16f }
                }
            };

            string summary = EnginePanelInspector.FormatEmpireFaithSummary(view);
            Assert(summary.Contains("`+62.0/t`", StringComparison.Ordinal) &&
                   !summary.Contains("SettlementsSum=", StringComparison.Ordinal) &&
                   summary.Contains("SumOfCityFaithNetFromDistricts=+71.0/t", StringComparison.Ordinal) &&
                   summary.Contains("from city fields", StringComparison.Ordinal),
                $"FormatEmpireFaithSummary must match 62.0/t via LiveMeasures and label SumOfCityFaithNetFromDistricts=+71.0/t:\n{summary}");

            string sidonPanel = EnginePanelInspector.InspectPanel(view, "cities", "101");
            Assert(sidonPanel.Contains("Faith=`+46/t` (city total), FaithNetFromDistricts=`+58/t` (city field)", StringComparison.Ordinal) &&
                   !sidonPanel.Contains("included", StringComparison.Ordinal) && !sidonPanel.Contains("shown district rows"),
                $"City panel FormatSettlementFaith must distinguish the city field without inventing district rows:\n{sidonPanel}");

            // Legacy fallback when LiveMeasures is absent still compares CityReadings.Faith
            view.Settlements[0].LiveMeasures = null;
            view.Settlements[1].LiveMeasures = null;
            string legacySummary = EnginePanelInspector.FormatEmpireFaithSummary(view);
            Assert(legacySummary.Contains("SettlementsSum=+71.0/t", StringComparison.Ordinal),
                $"Legacy view without LiveMeasures must fall back to CityReadings.Faith:\n{legacySummary}");
        });

        run("R22-P1-A3: Army upgrade diagnostics preserve UpgradeUnavailableAtPosition & InsufficientMoney (UpgradeQuote.EnoughMoney==false) and truncate at word boundaries", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 240, bridgeVersion: "0.6.20");
            var army = new ArmyCompleteState
            {
                ArmyGuid = 9001UL, OwnerEmpireIndex = 0, Column = 12, Row = 8, TileIndex = 8 * 60 + 12,
                HasUpgradeRightHere = false,
                UpgradeFailureFlags = "UpgradeUnavailableAtPosition",
                OwnCondition = new OwnArmyConditionDto
                {
                    UpgradeQuote = new FormationCareQuote
                    {
                        MoneyExact = 360m, EnoughMoney = false, EnoughStrategicForOne = true,
                        ResourceEligibleUnitIds = new ulong[] { 501UL, 502UL }
                    }
                },
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 501UL, DefinitionName = "LandUnit_Era3_Pikemen", HasUpgrade = true, CanUpgradeNow = false, UpgradeDefinitionName = "LandUnit_Era4_LineInfantry", UpgradeCost = 180f, UpgradeCostExact = 180m },
                    new() { UnitGuid = 502UL, DefinitionName = "LandUnit_Era3_Pikemen", HasUpgrade = true, CanUpgradeNow = false, UpgradeDefinitionName = "LandUnit_Era4_LineInfantry", UpgradeCost = 180f, UpgradeCostExact = 180m }
                }
            };
            view.Military.OwnArmies.Add(army);

            string unitStatus = EnginePanelInspector.FormatUnitCareStatusWithReason(army, army.Units[0], upgrade: true);
            Assert(unitStatus.Contains("UpgradeUnavailableAtPosition", StringComparison.Ordinal) &&
                   unitStatus.Contains("InsufficientMoney", StringComparison.Ordinal),
                $"FormatUnitCareStatusWithReason must surface both UpgradeUnavailableAtPosition and InsufficientMoney:\n{unitStatus}");

            var miDiag = typeof(TurnPromptAssembler).GetMethod("FormatArmyUpgradeHealDiagnosticsLine", BindingFlags.NonPublic | BindingFlags.Static)!;
            string diagLine = (string)miDiag.Invoke(null, new object?[] { army, view })!;
            Assert(diagLine.Contains("UpgradeUnavailableAtPosition", StringComparison.Ordinal) &&
                   diagLine.Contains("InsufficientMoney", StringComparison.Ordinal),
                $"FormatArmyUpgradeHealDiagnosticsLine must never drop army-level UpgradeUnavailableAtPosition / InsufficientMoney:\n{diagLine}");

            var miShorten = typeof(TurnPromptAssembler).GetMethod("ShortenCompactDiagnostics", BindingFlags.NonPublic | BindingFlags.Static)!;
            string longInput = string.Join(" / ", Enumerable.Range(1, 12).Select(i => $"Unit#{i} -> Riflemen Unavailable (Cost=90 Money)"));
            string shortened = (string)miShorten.Invoke(null, new object[] { longInput })!;
            Assert(shortened.Length <= 300 &&
                   !shortened.Contains("Mone…", StringComparison.Ordinal) &&
                   !shortened.Contains("Mone...", StringComparison.Ordinal) &&
                   shortened.EndsWith("...", StringComparison.Ordinal),
                $"ShortenCompactDiagnostics must truncate at word boundaries without mid-word slices:\n{shortened}");
        });

        run("R22-P1-A4: Omit Money=unknown on non-cash diplomatic actions while keeping priced & genuine cash-transfer actions across panel, L2.9 and TacticalReplyPrompt", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 240);
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, OtherEmpireName = "Brazilians", OtherFactionName = "Civilization_Era5_Brazilians",
                OtherEraIndex = 5, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace",
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Economical", Status = "Countered", InitiatorEmpireIndex = 0, SignerEmpireIndex = 0,
                    TurnProposed = 239, Bribe = 150f, BribeExact = 150m
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "DeclareFormalWar", IsAvailable = true, CanAfford = true, InfluenceCostExact = 0m },
                    new() { Action = "ProposeEconomicalAgreement", IsAvailable = true, CanAfford = true, InfluenceCostExact = 50m },
                    new() { Action = "SignAgreement", IsAvailable = true, CanAfford = true, InfluenceCostExact = 0m },
                    new() { Action = "ProposeGift", IsAvailable = true, CanAfford = true, InfluenceCostExact = 0m }
                }
            };
            view.Diplomacy.MajorRelations.Add(rel);

            string panel = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(panel.Contains("`DeclareFormalWar`(Inf=0,", StringComparison.Ordinal) &&
                   panel.Contains("`ProposeEconomicalAgreement`(Inf=50,", StringComparison.Ordinal) &&
                   panel.Contains("`SignAgreement`(Money=unknown,Inf=0,", StringComparison.Ordinal) &&
                   !panel.Contains("`DeclareFormalWar`(Money=unknown", StringComparison.Ordinal) &&
                   !panel.Contains("`ProposeEconomicalAgreement`(Money=unknown", StringComparison.Ordinal),
                $"Diplomacy panel must omit Money=unknown on non-cash actions while keeping countered SignAgreement:\n{panel}");

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository()).PromptMarkdown;
            Assert(prompt.Contains("`DeclareFormalWar`(Inf=`0`,", StringComparison.Ordinal) &&
                   prompt.Contains("`SignAgreement`(Money=`unknown`,Inf=`0`,", StringComparison.Ordinal),
                $"L2.9 prompt must omit Money=unknown on non-cash actions:\n{prompt}");

            var miWake = typeof(TurnPromptAssembler).GetMethod("BuildWakeUpPeerDiplomacyDossier", BindingFlags.NonPublic | BindingFlags.Static)!;
            string wakeSection = (string)miWake.Invoke(null, new object?[] { view, 2 })!;
            Assert(wakeSection.Contains("`SignAgreement`(Money=unknown, Inf=0,", StringComparison.Ordinal) &&
                   !wakeSection.Contains("`ProposeEconomicalAgreement`(Money=unknown", StringComparison.Ordinal),
                $"TacticalReplyPrompt must omit Money=unknown on non-cash actions:\n{wakeSection}");

            Assert(EnginePanelInspector.DiplomaticMoney(rel.AvailableActions[0]) == "unknown",
                "Raw DiplomaticMoney helper must still return unknown when both costs are null.");
        });

        run("R22-P1-A5: DepositLine omits buyout/instant clauses on AlreadyExtracted rows and prints n/a or unknown instead of literal ?", () =>
        {
            var view = BuildBaseView();
            var city = new SettlementCompleteState { SettlementGuid = 791UL, Name = "Assur", Status = "City" };
            var extracted = new DepositDevelopmentOptionDto
            {
                Column = 10, Row = 5, TileIndex = 5 * 60 + 10, ResourceName = "Resource01",
                ExtractorDefinitionName = "Extension_Base_Strategic01", AlreadyExtracted = true,
                CanBuyWithMoney = false, CanBuyWithInfluence = false, CanBuyWithPopulation = false
            };
            var unextracted = new DepositDevelopmentOptionDto
            {
                Column = 12, Row = 5, TileIndex = 5 * 60 + 12, ResourceName = "Resource03",
                ExtractorDefinitionName = "Extension_Base_Strategic03", AlreadyExtracted = false,
                CanBuyWithMoney = false, CanBuyWithInfluence = true, CanBuyWithPopulation = false,
                MoneyTotalCost = null, InfluenceTotalCost = null, PopulationCost = null,
                MoneyInstantCost = null, InfluenceInstantCost = null, PopulationInstantCost = null
            };
            var miDep = typeof(ActionAvailabilityEvaluator).GetMethod("DepositLine", BindingFlags.NonPublic | BindingFlags.Static)!;
            string extLine = (string)miDep.Invoke(null, new object?[] { city, extracted, false, view })!;
            Assert(extLine.Contains("extracted=yes", StringComparison.Ordinal) &&
                   !extLine.Contains("buyout Money=", StringComparison.Ordinal) &&
                   !extLine.Contains("instant Money=", StringComparison.Ordinal),
                $"AlreadyExtracted deposit line must skip buyout/instant clauses:\n{extLine}");

            string unextLine = (string)miDep.Invoke(null, new object?[] { city, unextracted, false, view })!;
            Assert(unextLine.Contains("Money=no total=n/a", StringComparison.Ordinal) &&
                   unextLine.Contains("Influence=yes total=unknown", StringComparison.Ordinal) &&
                   unextLine.Contains("Population=no buyout=n/a", StringComparison.Ordinal) &&
                   unextLine.Contains("instant Money=n/a Influence=unknown Population=n/a", StringComparison.Ordinal) &&
                   !unextLine.Contains("total=?", StringComparison.Ordinal) &&
                   !unextLine.Contains("buyout=?", StringComparison.Ordinal),
                $"Unextracted deposit line must use n/a (disallowed) and unknown (allowed/unquoted) instead of ?:\n{unextLine}");
        });

        run("R22-P1-A6: AppendCompactPanelBreakdown & AppendBreakdownLineIfPresent group >=3 identical additive rows (9x Formidable Steeds +5 => x9 @ +5 = +45)", () =>
        {
            var view = BuildBaseView();
            view.Economy.InfluenceBreakdown = Enumerable.Range(0, 9)
                .Select(_ => new PropertyBreakdownLineDto { Label = "Formidable Steeds", Operation = "Add", Gain = 5f, GainExact = 5m })
                .Append(new PropertyBreakdownLineDto { Label = "Palace", Operation = "Add", Gain = 10f, GainExact = 10m })
                .ToList();

            string econPanel = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econPanel.Contains("Formidable Steeds [Add] (x9 @ +5 = +45)", StringComparison.Ordinal) &&
                   econPanel.Contains("Palace [Add]: `+10`", StringComparison.Ordinal),
                $"Economy panel AppendCompactPanelBreakdown must collapse 9x identical additive rows:\n{econPanel}");

            var promptSb = new StringBuilder();
            var miBreak = typeof(TurnPromptAssembler).GetMethod("AppendBreakdownLineIfPresent", BindingFlags.NonPublic | BindingFlags.Static)!;
            miBreak.Invoke(null, new object?[] { promptSb, "Engine Influence Breakdown", view.Economy.InfluenceBreakdown, 5, "view_panel(tab=\"economy\")" });
            string promptLine = promptSb.ToString();
            Assert(promptLine.Contains("Formidable Steeds [Add] (x9 @ +5 = +45)", StringComparison.Ordinal) &&
                   promptLine.Contains("Palace [Add]: `+10`", StringComparison.Ordinal),
                $"AppendBreakdownLineIfPresent must collapse 9x identical additive rows:\n{promptLine}");
        });

        run("R22-P2-A7..A11: Inactive countdown, Bribe Money unit, Affordable BuyFlags note, Frozen Alamak outpost, GrowthLoss=0 wording & Demand Deadline omission", () =>
        {
            var view = BuildBaseView();
            // A7: EliminationCountdown = inactive
            view.Meta.EliminationCountdown = -1;
            view.Meta.IsEliminationCountdownActive = false;
            string empPanel = EnginePanelInspector.InspectPanel(view, "empire", null);
            Assert(empPanel.Contains("EliminationCountdown = inactive", StringComparison.Ordinal) &&
                   !empPanel.Contains("-1 (inactive)", StringComparison.Ordinal),
                $"Inactive negative countdown must render EliminationCountdown = inactive:\n{empPanel}");

            // A8: Bribe Money unit
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2, OtherEmpireName = "Brazilians", IsFullyKnown = true, DiplomaticState = "Peace",
                BribeCosts = new List<BribeCostDto> { new() { Name = "Economical", Cost = 286.887f, CostExact = 286.887m } },
                Conflict = new EmbassyConflictDto { RelationState = "Peace" },
                ExternalTrade = new TradePartnerStateDto
                {
                    RoadStatus = "Active", TradeFailureFlags = "None", IsLuxuryTradeAllowed = true,
                    Offers = new List<TradedResourceOfferDto>
                    {
                        new()
                        {
                            ResourceType = "Resource11", ResourceName = "Luxury11", LocalizedName = "Salt",
                            AvailableCount = 2, PurchasedCount = 0, AffordableCount = 2,
                            MoneyCost = 40f, MoneyCostExact = 40m,
                            IncreaseTradeFailures = "TradeAgreementRequired", DecreaseTradeFailures = "None"
                        }
                    }
                }
            };
            view.Diplomacy.MajorRelations.Add(rel);
            view.Diplomacy.Demands.Add(new DemandDto
            {
                Index = 4, InitiatorEmpireIndex = 2, TargetEmpireIndex = 0,
                GrievanceType = "BorderTension", Status = "Valid", TargetGainType = "Money", MoneyValue = 200f, MoneyValueExact = 200m, TurnCreated = 238
            });
            string dip2 = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(dip2.Contains("Economical=286.887 Money", StringComparison.Ordinal), $"Bribe must include Money unit:\n{dip2}");
            Assert(dip2.Contains("treasury-only count; ignores BuyFlags", StringComparison.Ordinal) &&
                   dip2.Contains("Affordable=`2` (blocked by BuyFlags)", StringComparison.Ordinal),
                $"Trade panel must clarify Affordable legend & BuyFlags block:\n{dip2}");
            Assert(!dip2.Contains("Deadline=unreported", StringComparison.Ordinal),
                $"Incoming demand must omit misleading Deadline=unreported:\n{dip2}");

            string prompt = TurnPromptAssembler.Assemble(view, new ManualRepository()).PromptMarkdown;
            Assert(prompt.Contains("Affordable=2 (blocked by BuyFlags)", StringComparison.Ordinal),
                $"PromptCompaction TradeOfferTerms must append (blocked by BuyFlags):\n{prompt}");

            // A10a: Frozen Alamak outpost resource receipt
            view.Settlements.Add(new SettlementCompleteState
            {
                SettlementGuid = 7275UL, Name = "Alamak", Status = "Camp",
                GrowthStock = 40f, GrowthLimit = 100f, GrowthNet = -9.574f,
                LiveMeasures = new SettlementLiveMeasuresDto
                {
                    Growth = new CityGrowthDto { Stock = 40m, Limit = 100m, Net = -9.574m, Gain = 0m, Loss = 0m, GainOrLoss = 0m }
                }
            });
            var copper = new EmpireResourceStateDto
            {
                Name = "Strategic02", MapResourceName = "Resource02", LocalizedName = "Copper",
                IsStrategic = true, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                TotalAccessCount = 2f, TotalAccessCountExact = 2m,
                Receipt = new ResourceReceiptDto
                {
                    Cities = 0, Outposts = 0, Foreign = 0,
                    AccessesFromCities = new List<SettlementResourceSourceDto>(),
                    AccessesFromOutposts = new List<SettlementResourceSourceDto> { new() { SettlementGuid = 7275UL, Value = 2, Frozen = true } }
                }
            };
            string receipt = EnginePanelInspector.ResourceReceiptText(view, copper, compact: false);
            Assert(receipt.Contains("Frozen=2 at Alamak (7275) — excluded from Produced/TotalAccess", StringComparison.Ordinal) &&
                   receipt.Contains("do not add to TotalAccess", StringComparison.Ordinal),
                $"Frozen outpost receipt must name Alamak (7275) and clarify exclusion:\n{receipt}");

            // A10b: GrowthLoss=0 wording without deadband jargon or duplicated -9.574/t
            string alamakPanel = EnginePanelInspector.InspectPanel(view, "cities", "7275");
            int negCount = alamakPanel.Split("-9.574", StringSplitOptions.None).Length - 1;
            Assert(alamakPanel.Contains("GrowthLoss=0: mild deficit below starvation curve — stock flat, no pop loss", StringComparison.Ordinal) &&
                   !alamakPanel.Contains("deadband", StringComparison.OrdinalIgnoreCase) &&
                   negCount <= 1,
                $"GrowthForecast must replace deadband jargon and avoid repeating -9.574/t (negCount={negCount}):\n{alamakPanel}");
        });

        run("R22-P1-C4-Diplomacy: Lossless diplomacy compaction keeps multi-empire overview <= 10K, omits Congress/Minors on numeric targetId, and hoists Minors legends", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 240);
            for (int p = 1; p <= 3; p++)
            {
                var offers = new List<TradedResourceOfferDto>();
                for (int r = 1; r <= 20; r++)
                {
                    offers.Add(new TradedResourceOfferDto
                    {
                        ResourceType = $"Resource{r:D2}", ResourceName = r <= 6 ? $"Strategic{r:D2}" : $"Luxury{r:D2}",
                        LocalizedName = $"Res{r:D2}", IsStrategic = r <= 6,
                        AvailableCount = 4, PurchasedCount = r <= 2 ? 1 : 0, AffordableCount = 3,
                        MoneyCost = 50f, MoneyCostExact = 50m,
                        IncreaseTradeFailures = "None", DecreaseTradeFailures = "None",
                        ValidAccesses = r <= 2 ? new List<TradeResourceSourceDto> { new() { Value = 1 } } : new List<TradeResourceSourceDto>(),
                        FrozenAccesses = new List<TradeResourceSourceDto>()
                    });
                }
                view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = p, OtherEmpireName = $"Peer{p}", OtherFactionName = $"Civilization_Era5_Peer{p}",
                    OtherEraIndex = 5, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace",
                    ActiveAgreements = "FreeTrade", CurrentLevels = new AgreementLevelsDto { Economical = "FreeTrade" },
                    ExternalTrade = new TradePartnerStateDto
                    {
                        RoadStatus = "Active", TradeFailureFlags = "None", IsLuxuryTradeAllowed = true, IsStrategicTradeAllowed = true,
                        CurrentUpkeep = 24f, CurrentUpkeepExact = 24m, IncreaseResourceUpkeep = 36f, IncreaseResourceUpkeepExact = 36m,
                        DecreaseResourceUpkeep = 12f, DecreaseResourceUpkeepExact = 12m, Offers = offers
                    },
                    AvailableActions = new List<DiplomaticActionOptionDto>
                    {
                        new() { Action = "DeclareFormalWar", IsAvailable = true, CanAfford = true, InfluenceCostExact = 0m },
                        new() { Action = "ProposeAllianceTreaty", IsAvailable = true, CanAfford = true, InfluenceCostExact = 100m }
                    }
                });
            }
            view.Diplomacy.Grievances.Add(new GrievanceDto
            {
                Index = 1, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 2, GrievanceType = "BorderTension",
                Status = "Active", TargetGainType = "Money", MoneyValueExact = 300m
            });
            view.Diplomacy.InternationalCongress = new InternationalVoteStateDto
            {
                SnapshotKnown = true, ViewerEmpireIndex = 0, IsCivicVoteUnlocked = true, IsCrisisVoteUnlocked = true,
                IsIdeologicalConsensusUnlocked = true, NextSessionLeaderEmpireIndex = 1, NextSessionTurnBegin = 245,
                IdeologicalConsensuses = Enumerable.Range(0, 4).Select(i => new IdeologicalConsensusDto
                {
                    ConsensusIndex = i, DefinitionName = $"Axis_{i}", ContributionCountExact = 1, ContributionRequiredExact = 4
                }).ToList(),
                Options = Enumerable.Range(0, 12).Select(i => new CongressOptionDto
                {
                    Action = "start_civic_vote", ViewerEmpireIndex = 0, Definition = $"Civic_{i}", Flags = "CooldownActive"
                }).ToList()
            };
            for (int m = 4; m <= 9; m++)
            {
                view.Diplomacy.KnownMinorFactions.Add(new MinorFactionRelationDto
                {
                    MinorEmpireIndex = m, Name = $"Minor{m}", Status = "Zenith", EraIndex = 5, IsPeaceful = true,
                    HomeStatus = "City", RemainingLifeTurnsExact = 25m, TerritoryIndices = new List<int> { m + 10 },
                    MyPatronageStockExact = 50m, TotalPatronageExact = 150m, MyPatronageNetExact = 4m, MyPatronageShareExact = 0.333m,
                    CurrentPermission = "OpenContact", PatronizeFailures = "None",
                    PatronageGroups = new List<MinorPatronageGroupDto>
                    {
                        new() { Level = 0, RequiredStock = 0, RequiredShareExact = 0m, Treaties = new List<string> { "OpenContact" } },
                        new() { Level = 1, RequiredStock = 45, RequiredShareExact = 0.25m, Treaties = new List<string> { "TradingCharter", "MercenaryCharter" } }
                    },
                    EnactTreatyFailures = new List<string> { "OpenContact=None", "TradingCharter=None", "Assimilate=MinorPatronizationNotHighEnough" },
                    EnactTreatyCostsExact = new List<decimal?> { 0m, 200m, 800m }
                });
            }

            string overview = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
            Assert(overview.Length <= 10_000,
                $"Compacted 3-partner x 20-offer + 6-minor + Congress diplomacy overview must stay <= 10,000 chars (got {overview.Length}).");
            Assert(overview.Contains("view_panel(tab=\"trade\", targetId=\"2\")", StringComparison.Ordinal) &&
                   overview.Contains("view_panel(tab=\"diplomacy\", targetId=\"congress\")", StringComparison.Ordinal) &&
                   overview.Contains("view_panel(tab=\"minors\")", StringComparison.Ordinal) &&
                   !overview.Contains("(Aggrieved=E0 vs Offender=E2)", StringComparison.Ordinal),
                $"Diplomacy overview missing lossless pointers or grievance deduplication:\n{overview}");

            // Targeted partner filter MUST strictly omit Congress and KnownMinorFactions!
            string targeted = EnginePanelInspector.InspectPanel(view, "diplomacy", "2");
            Assert(targeted.Contains("### Empire #2 Peer2", StringComparison.Ordinal) &&
                   targeted.Contains("Trade `Resource01`", StringComparison.Ordinal) &&
                   !targeted.Contains("### International Congress", StringComparison.Ordinal) &&
                   !targeted.Contains("### Known Independent Peoples", StringComparison.Ordinal) &&
                   !targeted.Contains("minorId=4", StringComparison.Ordinal),
                $"Targeted diplomacy(targetId=\"2\") must omit Congress & Minors while preserving full partner offers:\n{targeted}");

            // Dedicated Minors tab deduplicates TotalPatronagePool, hoists YourInfluenceStock & shared PatronageGroups ONCE!
            string minors = EnginePanelInspector.InspectPanel(view, "minors", null);
            int poolDupes = minors.Split("TotalPatronagePool=", StringSplitOptions.None).Length - 1;
            int infCount = minors.Split("YourInfluenceStock=", StringSplitOptions.None).Length - 1;
            int groupHeaderCount = minors.Split("Shared Patronage Levels", StringSplitOptions.None).Length - 1;
            Assert(poolDupes == 0 && infCount == 1 && groupHeaderCount == 1,
                $"Minors panel must omit duplicate TotalPatronagePool and hoist YourInfluenceStock & PatronageGroups once (pool={poolDupes}, inf={infCount}, groups={groupHeaderCount}):\n{minors}");
        });

        run("R22-P1-C4-Economy: Lossless economy compaction stays <= 10K across 24 active resources, hoists legends/ManufactoryTech, omits default-zero Bought/Shared & groups breakdowns", () =>
        {
            var view = BuildBaseView(seat: 0, turn: 240);
            view.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new() { OtherEmpireIndex = 1, OtherEmpireName = "Indians", OtherIsAlive = true, ExternalTrade = new() { Offers = new() } },
                new() { OtherEmpireIndex = 2, OtherEmpireName = "Brazilians", OtherIsAlive = true, ExternalTrade = new() { Offers = new() } },
                new() { OtherEmpireIndex = 3, OtherEmpireName = "Egyptians", OtherIsAlive = true, ExternalTrade = new() { Offers = new() } }
            };
            view.Economy.MoneyBreakdown = Enumerable.Range(0, 12)
                .Select(_ => new PropertyBreakdownLineDto { Label = "Formidable Steeds", Operation = "Add", Gain = 5f, GainExact = 5m })
                .ToList();
            for (int i = 1; i <= 24; i++)
            {
                bool strat = i <= 6;
                string id = strat ? $"Strategic{i:D2}" : $"Luxury{i:D2}";
                view.Economy.Resources.Add(new EmpireResourceStateDto
                {
                    Name = id, MapResourceName = $"Resource{i:D2}", LocalizedName = $"Item{i:D2}",
                    IsStrategic = strat, HasAppeared = true, IsDiscovered = true, HaveGodAccess = false,
                    TotalAccessCount = 3f, TotalAccessCountExact = 3m,
                    ExtractedInOwnTerritories = 3, DepositsInOwnTerritories = 3, ProducedAccessCount = 3m,
                    IsExtractionUnlocked = true,
                    WondrousDefinitionName = strat ? null : $"Extension_Wondrous_Resource{i:D2}",
                    WondrousTechnologyName = strat ? null : "Technology_Era5_Patronage",
                    WondrousTechnologyKnown = strat ? null : true,
                    WondrousTechnologyResearched = strat ? null : true,
                    HasResourceSupremacy = strat ? null : false,
                    WorldTotalDepositsCount = strat ? null : 8,
                    SupremacyRequiredCount = strat ? null : 4,
                    ResourceDepositSupremacyRatio = strat ? null : 0.5f,
                    Receipt = new ResourceReceiptDto { Cities = 3, Outposts = 0, Foreign = 0 }
                });
            }

            string econ = EnginePanelInspector.InspectPanel(view, "economy", null);
            Assert(econ.Length <= 9_500,
                $"Compacted 24-resource economy panel must stay <= 9,500 chars (got {econ.Length}).");
            int manuOccurrences = econ.Split("ManufactoryTech=Technology_Era5_Patronage", StringSplitOptions.None).Length - 1;
            int shareOccurrences = econ.Split("Required share=50%", StringSplitOptions.None).Length - 1;
            Assert(manuOccurrences == 1 && shareOccurrences == 1 &&
                   econ.Contains("Shared Luxury Manufactory Rules", StringComparison.Ordinal) &&
                   !econ.Contains("(district access units / owned access units)", StringComparison.Ordinal) &&
                   !econ.Contains("(remaining units before budget)", StringComparison.Ordinal) &&
                   !econ.Contains("| OwnExtracted=", StringComparison.Ordinal) &&
                   !econ.Contains("BoughtFromForeign=`0`", StringComparison.Ordinal) &&
                   econ.Contains("Formidable Steeds [Add] (x12 @ +5 = +60)", StringComparison.Ordinal),
                $"Economy panel compaction invariants failed (manu={manuOccurrences}, share={shareOccurrences}):\n{econ}");
        });

        run("R22-P1-C4-Compactor: Body FAILED/ERROR in read-only panels compacts cleanly while structured headers stay protected, and 24K recent read-only cap keeps newest 1-2 verbatim", () =>
        {
            // (a) Read-only panel mentioning FAILED/ERROR/REJECTED inside body (telegram/manual prose) MUST compact!
            var msgs = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn" }
            };
            for (int r = 1; r <= 6; r++)
            {
                string body = r == 1
                    ? "## Diplomacy Overview\nTelegram from E2: Our siege FAILED and peace was REJECTED (ERROR in transit).\n" + new string('D', 14_000)
                    : r == 2
                    ? "ERROR [InvalidSelector]: Unknown tab 'bogus'.\n" + new string('E', 1_200)
                    : $"## Panel R{r}\n" + new string('P', 14_000);
                msgs.Add(new LlmChatMessage
                {
                    Role = "assistant", Content = $"step {r}",
                    ToolCalls = new List<LlmToolCall> { new() { Id = $"c{r}", Name = "view_panel", ArgumentsJson = "{\"tab\":\"diplomacy\"}" } }
                });
                msgs.Add(new LlmChatMessage { Role = "tool", ToolCallId = $"c{r}", Name = "view_panel", Content = body });
            }
            var m1 = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(msgs);
            string c1After = msgs.Single(m => m.ToolCallId == "c1").Content!;
            string c2After = msgs.Single(m => m.ToolCallId == "c2").Content!;
            Assert(m1.CompactedEntries >= 1 &&
                   c1After.StartsWith("[Compacted earlier read-only output from Round 1:", StringComparison.Ordinal) &&
                   c2After.StartsWith("ERROR [InvalidSelector]:", StringComparison.Ordinal),
                $"Body FAILED/ERROR in read-only panel must compact while structured ERROR [ header stays verbatim.\nc1={c1After}\nc2={c2After[..Math.Min(80, c2After.Length)]}");

            // (b) 4 giant 22K recent read-only panels (88K total > 64K): 24K recent cap compacts oldest recent panels while preserving newest 1-2 verbatim!
            var giantRecent = new List<LlmChatMessage>
            {
                new() { Role = "system", Content = "sys" },
                new() { Role = "user", Content = "turn" }
            };
            for (int r = 1; r <= 4; r++)
            {
                giantRecent.Add(new LlmChatMessage
                {
                    Role = "assistant", Content = $"step {r}",
                    ToolCalls = new List<LlmToolCall> { new() { Id = $"g{r}", Name = "view_panel", ArgumentsJson = $"{{\"tab\":\"cities\",\"page\":{r}}}" } }
                });
                giantRecent.Add(new LlmChatMessage
                {
                    Role = "tool", ToolCallId = $"g{r}", Name = "view_panel",
                    Content = $"## Cities Page {r}\n" + new string('C', 22_000)
                });
            }
            string newestOrig = giantRecent.Single(m => m.ToolCallId == "g4").Content!;
            var m2 = ToolOutputContinuationCompactor.ApplyToolOutputsOnly(giantRecent);
            int compactableAfter = ToolOutputContinuationCompactor.MeasureCompactableContinuationChars(giantRecent);
            Assert(m2.CompactedEntries >= 2 &&
                   compactableAfter <= ToolOutputContinuationCompactor.ReadOnlyTargetChars &&
                   giantRecent.Single(m => m.ToolCallId == "g4").Content == newestOrig,
                $"Recent 24K read-only cap must bring 4x22K panels <= 60K while preserving newest verbatim (compacted={m2.CompactedEntries}, after={compactableAfter}).");
        });

        run("R22-P0-C3: ReplyFrame retries equal (SandboxFrame, CapturedAtUtc) within attempt loop without crashing, accepts equal-clock frame advance, and rejects rollback", () =>
        {
            var baseTime = DateTimeOffset.UnixEpoch.AddSeconds(500);
            var prev = new ReplyFrame("g1", "l1", 100, baseTime, false, new Dictionary<int, ReplyFrame.Signal?>());

            // (a) Attempt 0 returns identical (100, baseTime); Attempt 1 advances clock by 1ms -> succeeds!
            int ovCalls = 0;
            using var handler1 = new DelegateHttpHandler(req =>
            {
                int call = Interlocked.Increment(ref ovCalls);
                var ts = call == 1 ? baseTime : baseTime.AddMilliseconds(16);
                var ov = new GameOverviewDto
                {
                    IsInGame = true, GameId = "g1", LoadId = "l1", Turn = 10, SandboxFrame = 100,
                    CapturedAtUtc = ts, PluginVersion = "0.6.20", NumberOfMajorEmpires = 2, WorldWrap = true,
                    MajorEmpires = new List<EmpireSummaryDto> { new() { EmpireIndex = 0, IsAlive = true }, new() { EmpireIndex = 1, IsAlive = true } }
                };
                return JsonResponse(ov);
            });
            using var bridge1 = new BridgeApiClient(new HttpClient(handler1) { BaseAddress = new Uri("http://offline.invalid/") });
            var res1 = ReplyFrame.CaptureAsync(bridge1, 10, Array.Empty<int>(), prev, afterReady: false, CancellationToken.None).GetAwaiter().GetResult();
            Assert(ovCalls == 2 && res1.Frame == 100 && res1.Captured == baseTime.AddMilliseconds(16),
                $"Equal (frame, clock) must retry and succeed once clock advances (calls={ovCalls}).");

            // (b) SandboxFrame advanced (101 > 100) within same Windows 15.625ms tick (CapturedAtUtc == baseTime) -> succeeds immediately!
            int ovCalls2 = 0;
            using var handler2 = new DelegateHttpHandler(_ =>
            {
                Interlocked.Increment(ref ovCalls2);
                return JsonResponse(new GameOverviewDto
                {
                    IsInGame = true, GameId = "g1", LoadId = "l1", Turn = 10, SandboxFrame = 101,
                    CapturedAtUtc = baseTime, PluginVersion = "0.6.20", NumberOfMajorEmpires = 2, WorldWrap = true,
                    MajorEmpires = new List<EmpireSummaryDto> { new() { EmpireIndex = 0, IsAlive = true }, new() { EmpireIndex = 1, IsAlive = true } }
                });
            });
            using var bridge2 = new BridgeApiClient(new HttpClient(handler2) { BaseAddress = new Uri("http://offline.invalid/") });
            var res2 = ReplyFrame.CaptureAsync(bridge2, 10, Array.Empty<int>(), prev, afterReady: false, CancellationToken.None).GetAwaiter().GetResult();
            Assert(ovCalls2 == 1 && res2.Frame == 101 && res2.Captured == baseTime,
                $"Same-tick SandboxFrame advance must succeed immediately without crashing (calls={ovCalls2}).");

            // (c) Clock rollback (CapturedAtUtc < clock) MUST still fail closed immediately!
            int ovCalls3 = 0;
            using var handler3 = new DelegateHttpHandler(_ =>
            {
                Interlocked.Increment(ref ovCalls3);
                return JsonResponse(new GameOverviewDto
                {
                    IsInGame = true, GameId = "g1", LoadId = "l1", Turn = 10, SandboxFrame = 100,
                    CapturedAtUtc = baseTime.AddMilliseconds(-1), PluginVersion = "0.6.20", NumberOfMajorEmpires = 2, WorldWrap = true,
                    MajorEmpires = new List<EmpireSummaryDto> { new() { EmpireIndex = 0, IsAlive = true } }
                });
            });
            using var bridge3 = new BridgeApiClient(new HttpClient(handler3) { BaseAddress = new Uri("http://offline.invalid/") });
            bool threw = false;
            try { ReplyFrame.CaptureAsync(bridge3, 10, Array.Empty<int>(), prev, afterReady: false, CancellationToken.None).GetAwaiter().GetResult(); }
            catch (InvalidDataException) { threw = true; }
            Assert(threw && ovCalls3 == 1, $"Clock rollback must fail closed immediately (threw={threw}, calls={ovCalls3}).");
        });

        run("R22-P0-C4: QueueExecution records local PendingOrUnverified GameActionResultDto in AuditedActions on transport error and mismatched reply", () =>
        {
            static EmpireCompleteHumanView QueueView(int frame)
            {
                var v = BuildBaseView(seat: 0, turn: 240);
                v.Meta.SandboxFrame = frame;
                v.Meta.SeatObservationSequence=frame;v.Meta.CapturedAtUtc=DateTimeOffset.UnixEpoch.AddMilliseconds(frame);
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 791UL, Name = "Assur", Status = "City", IsAbleToProduce = true,
                    AvailableConstructions = new List<AvailableConstructionDto>
                    {
                        new() { DefinitionName = "Infrastructure_Test", IsAvailable = true, IsPositionable = false, ProductionCost = 60f }
                    }
                });
                return v;
            }

            foreach (string mode in new[] { "transport", "mismatch" })
            {
                var before = QueueView(10);
                var after = QueueView(11);
                var plan = EditableQueueToolHandler.MakeQueuePlan(
                    before, "q-audit-1",
                    new Dictionary<string, string> { ["op"] = "add", ["cityId"] = "791", ["item"] = "Infrastructure_Test" },
                    research: false);
                var outcome = EditableQueueToolHandler.ExecuteSteps(
                    before, plan, (_, _) => Task.CompletedTask,
                    cmd => mode == "transport"
                        ? throw new HttpRequestException("simulated drop")
                        : Task.FromResult(new GameActionResultDto { ActionId = "foreign-id", ActionType = cmd.ActionType, Succeeded = true, OrderResponse = "Valid" }),
                    _ => Task.FromResult<EmpireCompleteHumanView?>(after),
                    CancellationToken.None).GetAwaiter().GetResult();

                Assert(!outcome.Succeeded &&
                       outcome.ErrorCode == "PendingOrUnverified" &&
                       outcome.AuditedActions.Count == 1 &&
                       outcome.AuditedActions[0].Cmd.ActionId == plan.Orders[0].ActionId &&
                       outcome.AuditedActions[0].Res.ActionId == plan.Orders[0].ActionId &&
                       outcome.AuditedActions[0].Res.OutcomeKind == OrderOutcomeKind.PendingOrUnverified &&
                       OrderAudit.Kind(outcome.AuditedActions[0].Res) == OrderAudit.Pending,
                    $"QueueExecution {mode} must record local PendingOrUnverified audit entry before returning.");
            }
        });

        run("R22-P1-C5: ArenaMatchRunner retries wake-up after transient empty liveView without poisoning signature and expires cleanly when afterReady sees turn+1", () =>
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            // (a) Transient liveView == null (503 on full view) on Wave 1 -> signature is NOT recorded, so Wave 2 retries the exact seat!
            int ovN = 0, fullCalls = 0;
            using var handlerTransient = new DelegateHttpHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                bool fresh = req.RequestUri.Query.Contains("fresh=true");
                bool full = req.RequestUri.Query.Contains("includeHexes=true");
                if (path == "/api/v1/game/overview")
                {
                    int n = Interlocked.Increment(ref ovN);
                    return JsonResponse(new GameOverviewDto
                    {
                        IsInGame = true, GameId = "g-w", LoadId = "l-w", Turn = 5, SandboxFrame = 10 + n,
                        CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(100 + n), PluginVersion = "0.6.20",
                        NumberOfMajorEmpires = 2, WorldWidth = 60, WorldHeight = 40, WorldWrap = true,
                        MajorEmpires = new List<EmpireSummaryDto> { new() { EmpireIndex = 0, IsAlive = true }, new() { EmpireIndex = 1, IsAlive = true } }
                    });
                }
                int seat = int.Parse(path.Split('/')[4]);
                if (full)
                {
                    int fc = Interlocked.Increment(ref fullCalls);
                    if (fc <= 2) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                    var deadStop = BuildBaseView(seat: seat, turn: 5);
                    deadStop.Meta.GameId = "g-w"; deadStop.Meta.LoadId = "l-w"; deadStop.Meta.IsAlive = false;
                    deadStop.Meta.NumberOfMajorEmpires = 2; deadStop.Meta.KnownFameStandings.Clear();
                    deadStop.Map.HexTilesIncluded = true;
                    return JsonResponse(deadStop);
                }
                var v = BuildBaseView(seat: seat, turn: 5);
                v.Meta.GameId = "g-w"; v.Meta.LoadId = "l-w"; v.Meta.SandboxFrame = 10 + ovN;
                v.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(100 + ovN);
                v.Meta.NumberOfMajorEmpires = 2; v.Meta.KnownFameStandings.Clear(); v.Map.HexTilesIncluded = false;
                if (seat == 1)
                {
                    v.EraAndCulture.HasChosenNextFaction = true;
                    v.EraAndCulture.IsNextFactionConfirmed = false;
                    v.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto { IsChosen = true, IsConfirmed = false, CanConfirm = true, CanCancel = true, NextFactionName = "Culture_A" };
                }
                return JsonResponse(v);
            });
            using var bridgeT = new BridgeApiClient(new HttpClient(handlerTransient) { BaseAddress = new Uri("http://offline.invalid/") });
            bridgeT.BindLiveMatch(new GameOverviewDto { IsInGame = true, GameId = "g-w", LoadId = "l-w", Turn = 5, PluginVersion = "0.6.20", NumberOfMajorEmpires = 2 });
            bridgeT.BindPlayerTurn(5);
            var runnerT = new ArenaMatchRunner(new ArenaMatchConfig { EmpireCount = 2, MaxSubPhasesPerTurn = 3, MaxSameTurnWakeUpWaves = 2 }, bridgeT, null!, null!);
            var mi = typeof(ArenaMatchRunner).GetMethod("RunSameTurnMandatoryWakeUpWavesAsync", priv)!;
            var inpT = Activator.CreateInstance(mi.GetParameters()[3].ParameterType, true)!;
            var seats = new List<EmpireSummaryDto> { new() { EmpireIndex = 0, IsAlive = true }, new() { EmpireIndex = 1, IsAlive = true } };
            try { ((Task<bool>)mi.Invoke(runnerT, new object?[] { 5, seats, null, inpT, null, CancellationToken.None, false })!).GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex.GetType().Name == "PlayerInputRequiredException") { }
            Assert(fullCalls == 3,
                $"Transient 503/null liveView on Wave 1 (2 attempts) must NOT poison wake signature so Wave 2 retries seat 1 (fullCalls={fullCalls}).");

            // (b) afterReady==true and liveView returns Turn==turn+1 -> adds to expired, verifies overview turn+1, returns true!
            int ovN2 = 0;
            using var handlerAdv = new DelegateHttpHandler(req =>
            {
                var path = req.RequestUri!.AbsolutePath;
                bool full = req.RequestUri.Query.Contains("includeHexes=true");
                if (path == "/api/v1/game/overview")
                {
                    int n = Interlocked.Increment(ref ovN2);
                    return JsonResponse(new GameOverviewDto
                    {
                        IsInGame = true, GameId = "g-a", LoadId = "l-a", Turn = n >= 2 ? 6 : 5, SandboxFrame = 20 + n,
                        CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(200 + n), PluginVersion = "0.6.20",
                        NumberOfMajorEmpires = 2, WorldWidth = 60, WorldHeight = 40, WorldWrap = true,
                        MajorEmpires = new List<EmpireSummaryDto> { new() { EmpireIndex = 0, IsAlive = true }, new() { EmpireIndex = 1, IsAlive = true } }
                    });
                }
                int seat = int.Parse(path.Split('/')[4]);
                var v = BuildBaseView(seat: seat, turn: full ? 6 : 5);
                v.Meta.GameId = "g-a"; v.Meta.LoadId = "l-a"; v.Meta.SandboxFrame = 20 + ovN2;
                v.Meta.CapturedAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(200 + ovN2);
                v.Meta.NumberOfMajorEmpires = 2; v.Meta.KnownFameStandings.Clear(); v.Map.HexTilesIncluded = full;
                if (!full && seat == 1)
                {
                    v.EraAndCulture.HasChosenNextFaction = true;
                    v.EraAndCulture.IsNextFactionConfirmed = false;
                    v.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto { IsChosen = true, IsConfirmed = false, CanConfirm = true, CanCancel = true, NextFactionName = "Culture_A" };
                }
                return JsonResponse(v);
            });
            using var bridgeA = new BridgeApiClient(new HttpClient(handlerAdv) { BaseAddress = new Uri("http://offline.invalid/") });
            bridgeA.BindLiveMatch(new GameOverviewDto { IsInGame = true, GameId = "g-a", LoadId = "l-a", Turn = 5, PluginVersion = "0.6.20", NumberOfMajorEmpires = 2 });
            bridgeA.BindPlayerTurn(5);
            var runnerA = new ArenaMatchRunner(new ArenaMatchConfig { EmpireCount = 2, MaxSubPhasesPerTurn = 3, MaxSameTurnWakeUpWaves = 2 }, bridgeA, null!, null!);
            var inpA = Activator.CreateInstance(mi.GetParameters()[3].ParameterType, true)!;
            bool advanced = ((Task<bool>)mi.Invoke(runnerA, new object?[] { 5, seats, null, inpA, null, CancellationToken.None, true })!).GetAwaiter().GetResult();
            Assert(advanced, "afterReady wake-up seeing liveView.Meta.Turn == turn+1 must expire cleanly and return true.");
        });

        run("R22-P2-C2: OpenAiStreamingClient omits empty reasoning_content on non-thinking tool turns and enables thinking for medium & xhigh on DeepSeek/Qwen", () =>
        {
            Assert(new LlmStreamCallResult().ReasoningContent == null,
                "Fresh LlmStreamCallResult.ReasoningContent must default to null (never empty string).");

            var toolMsgEmptyReasoning = new List<LlmChatMessage>
            {
                new()
                {
                    Role = "assistant", Content = null, ReasoningContent = "",
                    ToolCalls = new List<LlmToolCall> { new() { Id = "tc1", Name = "view_panel", ArgumentsJson = "{}" } }
                }
            };
            var nonThinking = new LlmEndpointProfile { BaseUrl = "https://api.openai.com/v1", Model = "gpt-5", ReasoningEffort = "" };
            using var docNon = JsonDocument.Parse(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(nonThinking, toolMsgEmptyReasoning, false, new List<object> { new { } }, "auto", false));
            Assert(!docNon.RootElement.GetProperty("messages")[0].TryGetProperty("reasoning_content", out _),
                "Non-thinking profile must omit empty reasoning_content on tool-call turns.");

            toolMsgEmptyReasoning[0].ReasoningContent = "explicit thought";
            using var docNonFilled = JsonDocument.Parse(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(nonThinking, toolMsgEmptyReasoning, false, new List<object> { new { } }, "auto", false));
            Assert(docNonFilled.RootElement.GetProperty("messages")[0].GetProperty("reasoning_content").GetString() == "explicit thought",
                "Non-empty reasoning_content must still serialize when explicitly present.");

            toolMsgEmptyReasoning[0].ReasoningContent = "";
            var dsXs = new LlmEndpointProfile { BaseUrl = "https://relay.example.invalid/v1", Model = "deepseek-v4.1-flash-1017", ReasoningEffort = "medium" };
            using var docDsMed = JsonDocument.Parse(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(dsXs, toolMsgEmptyReasoning, false, new List<object> { new { } }, "auto", false));
            Assert(docDsMed.RootElement.GetProperty("messages")[0].TryGetProperty("reasoning_content", out _) &&
                   docDsMed.RootElement.GetProperty("thinking").GetProperty("type").GetString() == "enabled",
                "DeepSeek PreserveToolHistory must preserve reasoning_content and enable thinking for effort='medium'.");

            dsXs.ReasoningEffort = "xhigh";
            using var docDsXhigh = JsonDocument.Parse(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(dsXs, toolMsgEmptyReasoning, false, new List<object> { new { } }, "auto", false));
            Assert(docDsXhigh.RootElement.GetProperty("thinking").GetProperty("type").GetString() == "enabled",
                "DeepSeek must enable thinking for effort='xhigh'.");

            var qwenXs = new LlmEndpointProfile { BaseUrl = "https://relay.example.invalid/v1", Model = "qwen4-max", ReasoningEffort = "medium", ThinkingBudget = 65536 };
            using var docQwenMed = JsonDocument.Parse(OpenAiStreamingClient.BuildChatCompletionsPayloadJson(qwenXs, toolMsgEmptyReasoning, false, new List<object> { new { } }, "auto", false));
            Assert(docQwenMed.RootElement.GetProperty("enable_thinking").GetBoolean() &&
                   docQwenMed.RootElement.GetProperty("thinking_budget").GetInt32() == 65536,
                "Qwen must enable thinking for effort='medium'.");
        });

        run("R22-P2-C3: StateDiffVerifier ransack_tile receipt gate uses SupportsBridgeVersion(0.6.20+) across 0.6.20, 0.6.21 & 0.7.0", () =>
        {
            foreach (string ver in new[] { "0.6.20", "0.6.21", "0.7.0" })
            {
                var before = BuildBaseView(seat: 0, turn: 240, bridgeVersion: ver);
                before.Meta.SandboxFrame = 100;
                before.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 901UL, OwnerEmpireIndex = 0, Column = 5, Row = 5, TileIndex = 5 * 60 + 5,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 1f } }
                });
                var after = BuildBaseView(seat: 0, turn: 240, bridgeVersion: ver);
                after.Meta.SandboxFrame = 101;
                after.Military.OwnArmies.Add(new ArmyCompleteState
                {
                    ArmyGuid = 901UL, OwnerEmpireIndex = 0, Column = 5, Row = 5, TileIndex = 5 * 60 + 5,
                    Units = new List<UnitCompleteState> { new() { UnitGuid = 1UL, MovementRatio = 1f } }
                });
                var cmd = new GameActionCommandDto
                {
                    ActionId = "ran-1", ActionType = "ransack_tile",
                    Parameters = new Dictionary<string, string> { ["armyGuid"] = "901" }
                };
                var res = new GameActionResultDto { ActionId = "ran-1", ActionType = "ransack_tile", Succeeded = true, OrderResponse = "Valid", OrderType = "OrderRansack" };
                var (outcome, feedback) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, res, before, after);
                Assert(outcome == OrderOutcomeKind.PendingOrUnverified &&
                       feedback.Contains("Ransack", StringComparison.OrdinalIgnoreCase),
                    $"Bridge {ver} must enter RansackReceipt (>= 0.6.20) instead of failing equality with ArenaRelease.Current (got {outcome}: {feedback}).");
            }
        });

        run("R22-Hygiene: Track 2 files stay strictly <= 980 lines (with tight legacy sub-caps) and contain zero LocalEmpire or EffectMapper references", () =>
        {
            string root = FindRepoRoot();
            var files = new (string Rel, int MaxLines, bool CheckSymbols)[]
            {
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.cs", 900, true),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 890, true),
                ("src/HumankindArena.CliHost/Panels/PanelInspectorCore.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/SettlementDynamics.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/SettlementPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/FormationCareLabels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryRosterDetail.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/OccupationReading.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/CongressPanel.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs", 975, true),
                ("src/HumankindArena.CliHost/Panels/EconomyAndTradePanels.cs", 980, true),
                ("src/HumankindArena.CliHost/Panels/ResourceReceipts.cs", 980, true),
                ("src/HumankindArena.CliHost/ActionAvailabilityDepositHelpers.cs", 980, true),
                ("src/HumankindArena.CliHost/Prompts/Batch2PromptFormatters.cs", 980, true),
                ("src/HumankindArena.CliHost/Prompts/PromptCompaction.cs", 980, true),
                ("src/HumankindArena.CliHost/Prompts/TacticalReplyPrompt.cs", 970, true),
                ("src/HumankindArena.CliHost/Prompts/TurnPromptAssembler.cs", 980, true),
                ("src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Llm/ToolOutputContinuationCompactor.cs", 970, true),
                ("src/HumankindArena.Orchestrator/ReplyFrame.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tools/Queues/QueueExecution.cs", 980, true),
                ("src/HumankindArena.Orchestrator/ArenaMatchRunner.cs", 980, true),
                ("src/HumankindArena.Orchestrator/ArenaMatchRunner.Readiness.cs", 980, true),
                ("src/HumankindArena.Orchestrator/OpenAiStreamingClient.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs", 980, true),
                ("src/HumankindArena.Orchestrator/Tests/Round22UxCompactionAndStability20Tests.cs", 980, false)
            };
            foreach (var (rel, maxLines, checkSymbols) in files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Track 2 file: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount > 0 && lineCount <= maxLines,
                    $"File {rel} has {lineCount} lines (limit <= {maxLines}).");
                if (checkSymbols)
                {
                    string text = File.ReadAllText(full);
                    Assert(!text.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                           !text.Contains("EffectMapper", StringComparison.OrdinalIgnoreCase),
                        $"Track 2 production file {rel} must contain zero LocalEmpire or EffectMapper references.");
                }
            }
        });
    }

    private static HttpResponseMessage JsonResponse(object data) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(data), Encoding.UTF8, "application/json") };

    private sealed class DelegateHttpHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _fn;
        public DelegateHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> fn) => _fn = fn;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(_fn(request));
    }
}
