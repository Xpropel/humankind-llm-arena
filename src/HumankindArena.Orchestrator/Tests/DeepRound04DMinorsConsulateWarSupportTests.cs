using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound04DMinorsConsulateWarSupportTests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView BuildRound4DView(
            int viewer = 1,
            int partner = 2,
            string state = "War",
            bool atWar = true,
            bool fullyKnown = true,
            bool expansionActive = true,
            bool hasConsulate = true)
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = viewer;
            v.Meta.NumberOfMajorEmpires = 4;
            v.Meta.GameId = "game-r4d";
            v.Meta.LoadId = "load-r4d";
            v.Meta.Turn = 120;
            v.Meta.SandboxFrame = 77;
            v.Meta.BridgeVersion = "0.6.17";
            v.Meta.IsAlive = true;
            v.Meta.KnownFameStandings = new List<FameStandingDto>
            {
                new() { EmpireIndex = viewer, IsSelf = true },
                new() { EmpireIndex = partner, IsSelf = false }
            };
            v.Diplomacy.GrievanceViewerEmpireIndex = viewer;
            v.Diplomacy.ExpansionActive = expansionActive;
            v.Diplomacy.HasConsulate = hasConsulate;
            v.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = partner,
                OtherEmpireName = "RivalEmpire",
                OtherFactionName = "Faction_Test",
                OtherEraIndex = 3,
                OtherIsAlive = true,
                IsFullyKnown = fullyKnown,
                DiplomaticState = state,
                IsAtWar = atWar,
                WarScoreStatus = atWar ? "Direct" : "None",
                MyWarSupport = 65f,
                TheirWarSupport = 42f,
                TheirWarSupportKnown = fullyKnown,
                WarSupportMaximum = 100f
            });
            return v;
        }

        Run("DeepR4D-1: All Round 4D DTOs default fail-closed to null/-1 (preserving native 0/false cleanly)", () =>
        {
            var rel = new MajorDiplomaticRelationDto();
            Assert(rel.TheirWarSupportDeltaOverTimeExact == null &&
                   rel.TheirWarSupportDeltaInstantExact == null &&
                   rel.TheirWarSupportMaximumExact == null &&
                   rel.TheirBaseWarSupportExact == null &&
                   rel.TheirTurnsBeforeOutOfWarSupport == null &&
                   rel.IsDefaultMoralActive == null &&
                   rel.LowMoralNotificationThresholdExact == null &&
                   rel.LeverageActionPointNetExact == null &&
                   rel.LeverageBonusFromExploitedConsulateExact == null &&
                   rel.SharedTechnologyCostReductionFactorExact == null &&
                   rel.SharedDiplomatLeverageFactorExact == null &&
                   rel.DestroyConsulateMoneyPenaltyExact == null &&
                   rel.SphereAgreementFoodBonusExact == null &&
                   rel.SphereAgreementProductionBonusExact == null &&
                   rel.MarkArmiesUnwelcomedDurationExact == null &&
                   rel.LastTurnInExpelArmyLeverageAction == null,
                "MajorDiplomaticRelationDto Round 4D fields must all default strictly to null.");

            var morale = new MoraleSideBreakdownDto();
            Assert(morale.MoraleDeltaMultiplierExact == null,
                "MoraleSideBreakdownDto.MoraleDeltaMultiplierExact must default to null.");

            var detailResp = new DiplomaticDetailResponse();
            Assert(detailResp.SharedUnits == null,
                "DiplomaticDetailResponse.SharedUnits must default to null.");

            var mf = new MinorFactionRelationDto();
            Assert(mf.HomeStatus == null &&
                   mf.CanAttackViewer == null &&
                   mf.HasActiveViewerPatronage == null &&
                   mf.IdeologicalAxes == null &&
                   mf.KnownPatronLeaderboard == null &&
                   mf.KnownCompetitorTreaties == null &&
                   mf.ActiveTreatyYields == null &&
                   mf.EnactTreatyBaseCostsWithoutProximity == null,
                "MinorFactionRelationDto Round 4D fields must all default strictly to null.");

            var merc = new RentableMercenaryArmyDto();
            Assert(merc.Units == null &&
                   merc.IsDefenderArmy == null &&
                   merc.RentDurationTurns == null,
                "RentableMercenaryArmyDto Round 4D fields must all default strictly to null.");

            var rank = new MinorPatronRankDto();
            Assert(rank.Rank == -1 && rank.EmpireIndex == -1 && !rank.IsViewer &&
                   rank.HasActivePatronage == null && rank.PatronageStockExact == null &&
                   rank.PatronageShareExact == null && rank.PatronageNetExact == null &&
                   rank.PatronageLevelApplied == null,
                "MinorPatronRankDto must default fail-closed.");

            var yields = new MinorActiveTreatyYieldsDto();
            Assert(yields.MoneyGainForMajorExact == null &&
                   yields.ResearchGainForMajorExact == null &&
                   yields.InfluenceGainForMajorExact == null &&
                   yields.TradeCostMultiplierExact == null &&
                   yields.RentCostMultiplierExact == null &&
                   yields.IdeologicalAxisModifierNetExact == null &&
                   yields.AgentPatronageBonusExact == null &&
                   yields.TradingPatronageBonusExact == null &&
                   yields.RentArmyPatronageBonusExact == null,
                "MinorActiveTreatyYieldsDto must default strictly to null.");

            var sharedPrev = new SharedUnitsPreviewDto();
            Assert(sharedPrev.ViewerEmpireIndex == -1 && sharedPrev.OtherEmpireIndex == -1 &&
                   sharedPrev.Units != null && sharedPrev.Units.Count == 0,
                "SharedUnitsPreviewDto must default fail-closed.");
        });

        Run("DeepR4D-2: FormatMoraleBreakdownPanel surfaces MoraleDeltaMultiplier (<0 scaling vs dormant) and opponent parity strictly on IsFullyKnown", () =>
        {
            var v = BuildRound4DView(viewer: 1, partner: 2, state: "War", atWar: true, fullyKnown: true);
            var rel = v.Diplomacy.MajorRelations[0];
            rel.IsDefaultMoralActive = false;
            rel.LowMoralNotificationThresholdExact = 20m;
            rel.TheirBaseWarSupportExact = 50m;
            rel.TheirWarSupportMaximumExact = 100m;
            rel.TheirWarSupportDeltaOverTimeExact = -3m;
            rel.TheirWarSupportDeltaInstantExact = -2m;
            rel.TheirTurnsBeforeOutOfWarSupport = 8.5f;

            var detail = new DiplomaticDetailResponse
            {
                SandboxFrame = 78,
                MyMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 1,
                    OpponentEmpireIndex = 2,
                    MoraleExact = 65m,
                    MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m,
                    BonusDefaultMoraleFromAffinityExact = 0m,
                    DeltaOverTimeTotalExact = 2m,
                    OverTimeLines = new List<MoraleDeltaLineDto>
                    {
                        new() { InfluenceCode = "Demands", Occurrences = 1, ValueExact = 2m, Label = "+2 from demands" }
                    },
                    DeltaInstantTotalExact = 0m,
                    MoraleDeltaMultiplierExact = 1.5m
                },
                TheirMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 2,
                    OpponentEmpireIndex = 1,
                    MoraleExact = 42m,
                    MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m,
                    BonusDefaultMoraleFromAffinityExact = 0m,
                    DeltaOverTimeTotalExact = -3m,
                    OverTimeLines = new List<MoraleDeltaLineDto>
                    {
                        new() { InfluenceCode = "OurCityOccupiedByThem", Occurrences = 1, ValueExact = -3m, Label = "-3 occupied city" }
                    },
                    DeltaInstantTotalExact = -2m,
                    InstantLines = new List<MoraleDeltaLineDto>
                    {
                        new() { InfluenceCode = "BattleLost", Occurrences = 1, ValueExact = -2m, Label = "-2 battle lost" }
                    },
                    MoraleDeltaMultiplierExact = 2m
                }
            };

            string panel = WarDiplomacyDetailPanels.FormatMoraleBreakdownPanel(v, rel, detail);
            Assert(panel.Contains("DefaultEquilibriumActive=`False`", StringComparison.Ordinal) &&
                   panel.Contains("LowWarSupportAlertThreshold=`20`", StringComparison.Ordinal) &&
                   panel.Contains("Opponent Embassy Snapshot Parity: Base=`50`, Max=`100`, DeltaOverTime=`-3/t`, DeltaInstant=`-2`, TurnsBeforeOutOfWarSupport=`8.5`", StringComparison.Ordinal) &&
                   panel.Contains("**No-Demands War-Support Scaling (`MoraleDeltaMultiplier`)**: `x2` applies to negative net delta (`-5 < 0`)", StringComparison.Ordinal) &&
                   panel.Contains("No-Demands War-Support Multiplier (`MoraleDeltaMultiplier`): `x1.5` (inactive while net delta `+2 >= 0`", StringComparison.Ordinal),
                $"Morale breakdown panel did not render opponent parity or MoraleDeltaMultiplier context as expected:\n{panel}");

            // Strict FoW gate: partial contact (IsFullyKnown == false) must suppress Opponent Embassy Snapshot Parity line.
            rel.IsFullyKnown = false;
            string partialPanel = WarDiplomacyDetailPanels.FormatMoraleBreakdownPanel(v, rel, detail);
            Assert(!partialPanel.Contains("Opponent Embassy Snapshot Parity", StringComparison.Ordinal),
                $"Partial contact must never leak Opponent Embassy Snapshot Parity:\n{partialPanel}");
        });

        Run("DeepR4D-3: Consulate live LeverageActionPointNet, bonuses, expel-army turn & RequestSharedUnitsInfo selector/FoW/formatter", () =>
        {
            var v = BuildRound4DView(viewer: 1, partner: 2, state: "Peace", atWar: false, fullyKnown: true, expansionActive: true, hasConsulate: true);
            var rel = v.Diplomacy.MajorRelations[0];
            rel.LeverageActionPointNetExact = 0m; // Preserve native zero!
            rel.LeverageBonusFromExploitedConsulateExact = 2.5m;
            rel.SharedTechnologyCostReductionFactorExact = 0.2m;
            rel.SharedDiplomatLeverageFactorExact = 0.25m;
            rel.DestroyConsulateMoneyPenaltyExact = 500m;
            rel.SphereAgreementFoodBonusExact = 10m;
            rel.SphereAgreementProductionBonusExact = 8m;
            rel.MarkArmiesUnwelcomedDurationExact = 5m;
            rel.LastTurnInExpelArmyLeverageAction = 124; // Active (> T120)
            rel.ConsulateAgreements.Add(new ConsulateAgreementDto
            {
                AgreementType = "SharedUnits",
                State = "Accepted",
                InitiatorEmpireIndex = 1,
                TurnActivated = 110
            });

            string dipPanel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(dipPanel.Contains("LeverageNet=0 LP/t", StringComparison.Ordinal) &&
                   dipPanel.Contains("ExploitedConsulateBonus=+2.5 LP/t", StringComparison.Ordinal) &&
                   dipPanel.Contains("ExpelArmyDuration=5t", StringComparison.Ordinal) &&
                   dipPanel.Contains("SharedTechCostReductionFactor=0.2", StringComparison.Ordinal) &&
                   dipPanel.Contains("SharedDiplomatLeverageFactor=0.25", StringComparison.Ordinal) &&
                   dipPanel.Contains("SphereFoodForOtherBonus=+10", StringComparison.Ordinal) &&
                   dipPanel.Contains("SphereProdForOtherBonus=+8", StringComparison.Ordinal) &&
                   dipPanel.Contains("DestroyConsulateMoneyPenalty=500", StringComparison.Ordinal) &&
                   dipPanel.Contains("Expel-Army leverage effect active until T124.", StringComparison.Ordinal) &&
                   dipPanel.Contains("targetId=\"2:shared_units\"", StringComparison.Ordinal) &&
                   !dipPanel.Contains("consulate_action(", StringComparison.Ordinal),
                $"Consulate live economy panel mismatch:\n{dipPanel}");

            // Past expel turn renders ended notice.
            rel.LastTurnInExpelArmyLeverageAction = 115;
            string endedPanel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(endedPanel.Contains("Last Expel-Army leverage effect ended T115.", StringComparison.Ordinal),
                $"Ended expel-army turn not rendered:\n{endedPanel}");

            // Partial contact must hide bilateral Consulate live economy.
            rel.IsFullyKnown = false;
            string partialDip = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(!partialDip.Contains("Consulate leverage economy", StringComparison.Ordinal) &&
                   !partialDip.Contains("targetId=\"2:shared_units\"", StringComparison.Ordinal),
                $"Partial contact must not expose bilateral Consulate economy:\n{partialDip}");
            rel.IsFullyKnown = true;

            // RequestSharedUnitsInfo selector parsing & FoW / expansion gating.
            Assert(LiveDiplomacyDetailsPanel.TryParseSelector("2:shared_units", out int pId, out string pKind) &&
                   pId == 2 && pKind == LiveDiplomacyDetailsPanel.SharedUnitsKind &&
                   LiveDiplomacyDetailsPanel.TryParseSelector("E2:shared_units", out int pId2, out string pKind2) &&
                   pId2 == 2 && pKind2 == LiveDiplomacyDetailsPanel.SharedUnitsKind,
                "shared_units selector must parse both `<id>:shared_units` and `E<id>:shared_units`.");

            // Reject when Diplomacy Expansion is inactive.
            var noExpView = BuildRound4DView(viewer: 1, partner: 2, state: "Peace", atWar: false, fullyKnown: true, expansionActive: false);
            var noExpRes = LiveDiplomacyDetailsPanel.ReadAsync(noExpView, 1, 120, "2:shared_units", null,
                (_, _, _) => throw new Exception("Should reject before bridge call when expansion inactive."), default).GetAwaiter().GetResult();
            Assert(!noExpRes.Succeeded && noExpRes.ErrorCode == "DiplomacyExpansionInactive",
                $"Expected DiplomacyExpansionInactive, got {noExpRes.ErrorCode}: {noExpRes.Feedback}");

            // Reject on partial contact (IsFullyKnown == false) or unmet empire.
            var partialView = BuildRound4DView(viewer: 1, partner: 2, state: "PartialyKnown", atWar: false, fullyKnown: false, expansionActive: true);
            var partialRes = LiveDiplomacyDetailsPanel.ReadAsync(partialView, 1, 120, "2:shared_units", null,
                (_, _, _) => throw new Exception("Should reject partial contact before bridge call."), default).GetAwaiter().GetResult();
            Assert(!partialRes.Succeeded && partialRes.ErrorCode == "SharedUnitsUnavailable",
                $"Expected SharedUnitsUnavailable on partial contact, got {partialRes.ErrorCode}");

            var unmetRes = LiveDiplomacyDetailsPanel.ReadAsync(v, 1, 120, "3:shared_units", null,
                (_, _, _) => throw new Exception("Should reject unmet empire before bridge call."), default).GetAwaiter().GetResult();
            Assert(!unmetRes.Succeeded && unmetRes.ErrorCode == "SharedUnitsUnavailable",
                $"Expected SharedUnitsUnavailable on unmet empire, got {unmetRes.ErrorCode}");

            // Valid RequestSharedUnitsInfo response passes safety check & renders cleanly.
            var validSharedReply = new DiplomaticDetailResponse
            {
                Selection = new DiplomaticDetailRequest
                {
                    Viewer = 1, Partner = 2, GameId = "game-r4d", LoadId = "load-r4d", Turn = 120,
                    Kind = LiveDiplomacyDetailsPanel.SharedUnitsKind
                },
                SandboxFrame = 78,
                SharedUnits = new SharedUnitsPreviewDto
                {
                    ViewerEmpireIndex = 1,
                    OtherEmpireIndex = 2,
                    Units = new List<SharedUnitOptionDto>
                    {
                        new()
                        {
                            UnitDefinitionName = "Unit_Era3_Knight_French",
                            LocalizedName = "Gendarmes",
                            IsAvailable = true,
                            IsProhibited = false,
                            CombatStrengthExact = 45m,
                            BaseStrengthExact = 43m,
                            LandSpeedExact = 6m,
                            AttackRangeExact = 1m,
                            VisionRangeExact = 4m,
                            UnitUpkeepExact = 14m
                        },
                        new()
                        {
                            UnitDefinitionName = "Unit_Era5_Special_Prohibited",
                            LocalizedName = "Secret Bomber",
                            IsAvailable = false,
                            IsProhibited = true,
                            IsAir = true,
                            CombatStrengthExact = 60m
                        }
                    }
                }
            };

            // Regressed frame must fail safety check.
            validSharedReply.SandboxFrame = 76;
            Assert(!LiveDiplomacyDetailsPanel.IsSharedUnitsReplySafe(v, validSharedReply.Selection, validSharedReply),
                "Regressed SandboxFrame must fail IsSharedUnitsReplySafe.");
            validSharedReply.SandboxFrame = 78;

            var okShared = LiveDiplomacyDetailsPanel.ReadAsync(v, 1, 120, "2:shared_units", null,
                (_, _, _) => Task.FromResult<DiplomaticDetailResponse?>(validSharedReply), default).GetAwaiter().GetResult();
            Assert(okShared.Succeeded &&
                   okShared.Feedback.Contains("Consulate Shared Units Preview: E2", StringComparison.Ordinal) &&
                   okShared.Feedback.Contains("Gendarmes", StringComparison.Ordinal) &&
                   okShared.Feedback.Contains("Available=`True`, Prohibited=`False`", StringComparison.Ordinal) &&
                   okShared.Feedback.Contains("Str=`45`", StringComparison.Ordinal) &&
                   okShared.Feedback.Contains("LandMP=`6`", StringComparison.Ordinal) &&
                   okShared.Feedback.Contains("[Air]", StringComparison.Ordinal) &&
                   okShared.Feedback.Contains("Prohibited=`True`", StringComparison.Ordinal),
                $"SharedUnits panel rendering mismatch:\n{okShared.Feedback}");
        });

        Run("DeepR4D-4: Independent Peoples extended data (IdeologicalAxes, KnownPatronLeaderboard, KnownCompetitorTreaties, ActiveTreatyYields, CostWithoutProximity, Mercenary Roster/Duration)", () =>
        {
            var v = BuildRound4DView(viewer: 1, partner: 2, state: "Peace", atWar: false, fullyKnown: true);
            v.Military.VisibleForeignArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 9001UL,
                OwnerEmpireIndex = 5,
                Column = 12,
                Row = 7,
                TileIndex = 12 + 7 * Math.Max(1, v.Meta.WorldWidth),
                CombatStrength = 44f,
                CombatStrengthExact = 44m,
                IsLocked = false
            });
            var minor = new MinorFactionRelationDto
            {
                MinorEmpireIndex = 5,
                Name = "Assyrians",
                Status = "Zenith",
                EraIndex = 2,
                IsPeaceful = true,
                RemainingLifeTurns = 30f,
                RemainingLifeTurnsExact = 30m,
                MyPatronageStock = 60f,
                MyPatronageStockExact = 60m,
                TotalPatronage = 150f,
                TotalPatronageExact = 150m,
                MyPatronageNet = 6f,
                MyPatronageNetExact = 6m,
                MyPatronageShare = 0.4f,
                MyPatronageShareExact = 0.4m,
                CurrentPermission = "RentArmy",
                HomeStatus = "City",
                CanAttackViewer = false,
                HasActiveViewerPatronage = true,
                IdeologicalAxes = new List<IdeologicalAxisDto>
                {
                    new() { AxisName = "Order", OrientationName = "Authority", Value = -40, SectionIndex = 1, IsActive = true },
                    new() { AxisName = "Economy", OrientationName = "Individualism", Value = 25, SectionIndex = 3, IsActive = true }
                },
                KnownPatronLeaderboard = new List<MinorPatronRankDto>
                {
                    new() { Rank = 1, EmpireIndex = 2, IsViewer = false, HasActivePatronage = true, PatronageStockExact = 70m, PatronageNetExact = 8m, PatronageLevelApplied = 2 },
                    new() { Rank = 2, EmpireIndex = 1, IsViewer = true, HasActivePatronage = true, PatronageStockExact = 60m, PatronageNetExact = 6m, PatronageLevelApplied = 1 }
                },
                KnownCompetitorTreaties = new List<MinorCompetitorTreatyDto>
                {
                    new() { Treaty = "TradingCharter", KnownMajorEmpireIndices = new List<int> { 2 } },
                    new() { Treaty = "Puppet", KnownMajorEmpireIndices = new List<int> { 2 } }
                },
                ActiveTreatyYields = new MinorActiveTreatyYieldsDto
                {
                    MoneyGainForMajorExact = 12m,
                    ResearchGainForMajorExact = 5m,
                    InfluenceGainForMajorExact = 4m,
                    TradeCostMultiplierExact = 0.75m,
                    RentCostMultiplierExact = 0.8m,
                    IdeologicalAxisModifierNetExact = 2m,
                    AgentPatronageBonusExact = 3m,
                    TradingPatronageBonusExact = 10m,
                    RentArmyPatronageBonusExact = 15m
                },
                EnactTreatyFailures = new List<string> { "OpenContact=None", "TradingCharter=None" },
                EnactTreatyCostsExact = new List<decimal?> { 0m, 40m },
                EnactTreatyBaseCostsWithoutProximity = new Dictionary<string, decimal>
                {
                    ["OpenContact"] = 0m,
                    ["TradingCharter"] = 50m
                },
                RentableArmies = new List<RentableMercenaryArmyDto>
                {
                    new()
                    {
                        ArmyGuid = 9001UL,
                        Column = 12,
                        Row = 7,
                        CombatStrength = 44f,
                        CombatStrengthExact = 44m,
                        UnitCount = 2,
                        RentCost = 120f,
                        RentCostExact = 120m,
                        LiveRentQuote = true,
                        RentFailureFlags = "None",
                        CanRentNow = true,
                        IsDefenderArmy = true,
                        RentDurationTurns = 15,
                        Units = new List<MercenaryUnitSummaryDto>
                        {
                            new() { DefinitionName = "Unit_Era2_Swordsman", LocalizedName = "Swordsmen", HealthPercent = 85f, CombatStrengthExact = 24m },
                            new() { DefinitionName = "Unit_Era2_Archer", LocalizedName = "Archers", HealthPercent = 100f, CombatStrengthExact = 20m }
                        }
                    }
                }
            };
            v.Diplomacy.KnownMinorFactions.Add(minor);

            string detail = EnginePanelInspector.FormatMinorPatronagePanelDetail(minor, 200f, 200m);
            Assert(detail.Contains("HomeStatus=`City`", StringComparison.Ordinal) &&
                   detail.Contains("CanAttackViewer=`False`", StringComparison.Ordinal) &&
                   detail.Contains("IdeologyAxes=[Order=-40(Authority), Economy=25(Individualism)]", StringComparison.Ordinal) &&
                   detail.Contains("KnownPatrons=[#1:E2(Stock=70), #2:YOU(Stock=60,Net=+6/t,L1)]", StringComparison.Ordinal) &&
                   !detail.Contains("E2(Stock=70,Net=", StringComparison.Ordinal) &&
                   detail.Contains("CompetitorTreaties=[Puppet:[E2]]", StringComparison.Ordinal) &&
                   !detail.Contains("CompetitorTreaties=[TradingCharter", StringComparison.Ordinal) &&
                   detail.Contains("ActiveTreatyYields=[Money=+12, Science=+5, Influence=+4, TradeCostMult=x0.75, RentCostMult=x0.8, IdeologyNet=+2, AgentBonus=+3, TradePatronageBonus=+10, RentPatronageBonus=+15]", StringComparison.Ordinal) &&
                   detail.Contains("TradingCharter(cost=`40` Inf (baseNoProx=`50`))", StringComparison.Ordinal) &&
                   detail.Contains("OpenContact(cost=`0` Inf)", StringComparison.Ordinal) &&
                   !detail.Contains("OpenContact(cost=`0` Inf (baseNoProx", StringComparison.Ordinal),
                $"Minor patronage detail rendering mismatch:\n{detail}");

            string mercStatus = EnginePanelInspector.FormatRentableMercenaryArmyStatus(v, minor, minor.RentableArmies[0]);
            Assert(mercStatus.Contains("Duration=15t", StringComparison.Ordinal) &&
                   mercStatus.Contains("Defender=True", StringComparison.Ordinal) &&
                   mercStatus.Contains("Roster=[", StringComparison.Ordinal) &&
                   mercStatus.Contains("Swordsmen", StringComparison.Ordinal) &&
                   mercStatus.Contains("85%HP", StringComparison.Ordinal) &&
                   mercStatus.Contains("Archers", StringComparison.Ordinal) &&
                   mercStatus.Contains("100%HP", StringComparison.Ordinal),
                $"Mercenary army status rendering mismatch:\n{mercStatus}");
        });

        Run("DeepR4D-5: CurrentRulesPanel rules/minors notes TotalMaxFactionCount=0 and deduplicates identical patronage tables", () =>
        {
            var v = BuildRound4DView();
            static PatronageRuleDto MakePat(string name, int bulkCap = 45) => new()
            {
                DefinitionName = name,
                NumberOfNonCenteredIdeologicalAxes = 2,
                Groups = new List<PatronageGroupRuleDto>
                {
                    new() { Index = 1, SwayBulkCap = bulkCap, SwayShareCapExact = 0.25m, Permission = "Trade", CanAutomaticalyEnactTreatyLost = false }
                },
                Treaties = new List<PatronageTreatyRuleDto>
                {
                    new() { DefinitionName = "Treaty_Trade", Treaty = "TradingCharter", GroupIndex = 1, CostRpnName = "Rpn_TradeCost", Permission = "Trade" }
                },
                RpnReferences = new Dictionary<string, string> { ["TradeBonus"] = "Rpn_TradeBonus" }
            };

            var disabledRules = new MatchRulesSnapshotDto
            {
                TradeAndMinors = new TradeAndMinorsRulesDto
                {
                    GlobalMaxMinorFactionFactor = 0f,
                    TotalMaxFactionCount = 0,
                    MaxNumberOfFactionSpawnsPerTurn = 0,
                    PatronageDefinitions = new List<PatronageRuleDto>
                    {
                        MakePat("Patronage_Peaceful", 45),
                        MakePat("Patronage_Violent", 45)
                    }
                }
            };

            string disabledPanel = CurrentRulesPanel.Format(v, disabledRules, null, "minors");
            Assert(disabledPanel.Contains("Note: Independent Peoples spawning is disabled in this match (TotalMaxFactionCount=0).", StringComparison.Ordinal) &&
                   disabledPanel.Contains("Patronage_Peaceful | NonCenteredIdeologyAxes=2", StringComparison.Ordinal) &&
                   disabledPanel.Contains("Patronage_Violent | Identical patronage table to `Patronage_Peaceful` (duplicate omitted).", StringComparison.Ordinal) &&
                   CountOccurrences(disabledPanel, "Treaty TradingCharter") == 1,
                $"rules/minors disabled notice or duplicate table deduplication mismatch:\n{disabledPanel}");

            // Distinct patronage tables must BOTH print in full, and TotalMaxFactionCount > 0 must NOT show the disabled notice.
            disabledRules.TradeAndMinors.TotalMaxFactionCount = 6;
            disabledRules.TradeAndMinors.PatronageDefinitions[1] = MakePat("Patronage_Violent", 60);
            string enabledPanel = CurrentRulesPanel.Format(v, disabledRules, null, "minors");
            Assert(!enabledPanel.Contains("Independent Peoples spawning is disabled", StringComparison.Ordinal) &&
                   !enabledPanel.Contains("duplicate omitted", StringComparison.Ordinal) &&
                   CountOccurrences(enabledPanel, "Treaty TradingCharter") == 2 &&
                   enabledPanel.Contains("BulkCap=45", StringComparison.Ordinal) &&
                   enabledPanel.Contains("BulkCap=60", StringComparison.Ordinal),
                $"rules/minors enabled distinct tables mismatch:\n{enabledPanel}");
        });

        Run("DeepR4D-6: Source hygiene — zero LocalEmpire/EffectMapper/forbidden UI snapshots, strict FoW gates, and line caps respected", () =>
        {
            string minorsExt = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs");
            string consulateFacts = V065Code("src/HumankindLLMBridge/Extractors/ConsulateFacts.cs");
            string l1Access = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");
            string minorQuotes = V065Code("src/HumankindLLMBridge/Extractors/MinorQuotes.cs");
            string warDetails = V065Code("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs");

            Assert(minorsExt.Contains("relDto.IsFullyKnown != true", StringComparison.Ordinal) &&
                   minorsExt.Contains("(minor.MajorEmpireMet & me.EmpireBits) == 0", StringComparison.Ordinal) &&
                   minorsExt.Contains("DiplomaticViewerRules.KnowsMajor", StringComparison.Ordinal) &&
                   minorsExt.Contains("RankedMajorEmpireIndexes", StringComparison.Ordinal) &&
                   minorsExt.Contains("MinorEmpireHomeStatus", StringComparison.Ordinal) &&
                   minorsExt.Contains("GetPatronageBonusForTrading", StringComparison.Ordinal) &&
                   minorsExt.Contains("GetPatronageBonusForRentArmy", StringComparison.Ordinal) &&
                   minorsExt.Contains("DefenderArmyGuids", StringComparison.Ordinal),
                "DiplomacyAndMinorExtractor.Minors.cs must enforce FoW gates and verified L1/AI bindings.");

            Assert(consulateFacts.Contains("LeverageActionPointNet", StringComparison.Ordinal) &&
                   consulateFacts.Contains("LeverageActionPointBonusFromExploitedConsulat", StringComparison.Ordinal) &&
                   consulateFacts.Contains("LastTurnInExpelArmyLeverageAction", StringComparison.Ordinal) &&
                   consulateFacts.Contains("ExpansionActive != true", StringComparison.Ordinal),
                "ConsulateFacts.cs must read live Consulate economy from viewer's Simulation.DiplomaticAmbassy.");

            Assert(minorQuotes.Contains("EnactTreatyBaseCostsWithoutProximity", StringComparison.Ordinal),
                "MinorQuotes.cs must capture out costWithoutCulturalProximity.");

            Assert(warDetails.Contains("RequestSharedUnitsInfo", StringComparison.Ordinal) &&
                   warDetails.Contains("OtherEmpireGUID", StringComparison.Ordinal) &&
                   warDetails.Contains("ExpansionActive == true", StringComparison.Ordinal) &&
                   warDetails.Contains("TryGetNoDemandsWarSupportMultipliers", StringComparison.Ordinal),
                "WarDiplomacyDetails.cs must wire RequestSharedUnitsInfo and no-demands war-support multiplier.");

            string[] forbiddenTokens = { "LocalEmpire", "EffectMapper", "MinorPatronageSnapshot", "DiplomaticSnapshot", "DiplomaticCursorSnapshot", "ArmyCursorSnapshot" };
            foreach (var (fileName, code) in new[]
            {
                ("DiplomacyAndMinorExtractor.Minors.cs", minorsExt),
                ("ConsulateFacts.cs", consulateFacts),
                ("DiplomacyAndMinorL1Access.cs", l1Access),
                ("MinorQuotes.cs", minorQuotes),
                ("WarDiplomacyDetails.cs", warDetails)
            })
            {
                foreach (string token in forbiddenTokens)
                {
                    Assert(!code.Contains(token, StringComparison.Ordinal),
                        $"{fileName} must NEVER reference forbidden token `{token}`.");
                }
            }

            Assert(V065LineCount("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs") <= 900,
                "CurrentRulesPanel.Sections.cs must stay <= 900 lines.");
            Assert(V065LineCount("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs") <= 980,
                "MilitaryAndDiplomacyPanels.Minor.cs must stay <= 980 lines.");

            string[] allOwned =
            {
                "src/HumankindArena.Contracts/DiplomacyExtendedParityModels.cs",
                "src/HumankindArena.Contracts/WarDiplomacyDetailModels.cs",
                "src/HumankindLLMBridge/Extractors/ConsulateFacts.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs",
                "src/HumankindLLMBridge/Extractors/MinorQuotes.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.Minors.cs",
                "src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs",
                "src/HumankindArena.Orchestrator/Tools/LiveDiplomacyDetailsPanel.cs",
                "src/HumankindArena.CliHost/Panels/ConsulatePanel.cs",
                "src/HumankindArena.CliHost/Panels/WarDiplomacyDetailPanels.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs",
                "src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound04DMinorsConsulateWarSupportTests.cs"
            };
            foreach (string relPath in allOwned)
            {
                Assert(V065FileExists(relPath), $"Owned file missing: {relPath}");
                int count = V065LineCount(relPath);
                Assert(count > 0 && count <= 980, $"Owned file {relPath} exceeds 980-line cap ({count} lines).");
            }
        });
    }
}
