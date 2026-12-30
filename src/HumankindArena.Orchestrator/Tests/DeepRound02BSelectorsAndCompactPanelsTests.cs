using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound02BSelectorsAndCompactPanelsTests(Action<string, Action> Run)
    {
        Run("Round02B-1: diplomacy routes congress (active & inactive), 2:war_score, 2:war_support cleanly and rejects invalid targetId with UnknownDiplomacySelector", () =>
        {
            // (a) Selector aliases in LiveDiplomacyDetailsPanel.TryParseSelector
            Assert(LiveDiplomacyDetailsPanel.TryParseSelector("2:war_score", out int p1, out string k1) &&
                   p1 == 2 && k1 == WarDiplomacyDetailChecks.WarScoreKind,
                "Expected `2:war_score` to parse as WarScoreKind for empire 2.");
            Assert(LiveDiplomacyDetailsPanel.TryParseSelector("E2:war_score", out int p2, out string k2) &&
                   p2 == 2 && k2 == WarDiplomacyDetailChecks.WarScoreKind,
                "Expected `E2:war_score` to parse as WarScoreKind for empire 2.");
            Assert(LiveDiplomacyDetailsPanel.TryParseSelector("2:war_support", out int p3, out string k3) &&
                   p3 == 2 && k3 == WarDiplomacyDetailChecks.MoraleKind,
                "Expected `2:war_support` to parse as MoraleKind for empire 2.");
            Assert(LiveDiplomacyDetailsPanel.TryParseSelector("E2:war_support", out int p4, out string k4) &&
                   p4 == 2 && k4 == WarDiplomacyDetailChecks.MoraleKind,
                "Expected `E2:war_support` to parse as MoraleKind for empire 2.");
            Assert(!LiveDiplomacyDetailsPanel.TryParseSelector("bogus_selector", out _, out _) &&
                   !LiveDiplomacyDetailsPanel.TryParseSelector("2:bogus", out _, out _),
                "Invalid diplomacy detail selectors must fail TryParseSelector.");

            // (b) LiveDiplomacyDetailsPanel.ReadAsync renders war_score & war_support end-to-end
            var warView = FieldView(1);
            warView.Meta.Turn = 356;
            warView.Meta.SandboxFrame = 70;
            warView.Meta.GameId = "g-2b";
            warView.Meta.LoadId = "l-2b";
            warView.Diplomacy.GrievanceViewerEmpireIndex = 1;
            warView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 0,
                OtherEmpireName = "EmpireZeroSentinel",
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                IsAtWar = false,
                WarScoreStatus = "None"
            });
            warView.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Carthaginians",
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true,
                WarScoreStatus = "Direct",
                MyCurrentWarScoreExact = 55m,
                TheirCurrentWarScoreExact = 15m,
                MyWarSupport = 80f,
                TheirWarSupport = 35f,
                TheirWarSupportKnown = true
            });
            warView.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0, IsSelf = false });

            var warResp = new DiplomaticDetailResponse
            {
                Selection = new DiplomaticDetailRequest
                {
                    Viewer = 1, Partner = 2, GameId = "g-2b", LoadId = "l-2b", Turn = 356,
                    Kind = WarDiplomacyDetailChecks.WarScoreKind
                },
                SandboxFrame = 70,
                MyWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 1, OpponentEmpireIndex = 2, TotalWarScoreExact = 55m,
                    FromCapturedCitiesExact = 55m, CapturedCityTerritoriesCount = 2
                },
                TheirWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 2, OpponentEmpireIndex = 1, TotalWarScoreExact = 15m,
                    FromDemandsExact = 15m, DemandsCount = 1
                }
            };
            var wsRes = LiveDiplomacyDetailsPanel.ReadAsync(warView, 1, 356, "2:war_score", null,
                (_, _, _) => Task.FromResult<DiplomaticDetailResponse?>(warResp), default).GetAwaiter().GetResult();
            Assert(wsRes.Succeeded && wsRes.Feedback.Contains("55", StringComparison.Ordinal),
                $"Expected `2:war_score` to render warscore breakdown; got: {wsRes.Feedback}");

            var moraleResp = new DiplomaticDetailResponse
            {
                Selection = new DiplomaticDetailRequest
                {
                    Viewer = 1, Partner = 2, GameId = "g-2b", LoadId = "l-2b", Turn = 356,
                    Kind = WarDiplomacyDetailChecks.MoraleKind
                },
                SandboxFrame = 70,
                MyMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 1, OpponentEmpireIndex = 2, MoraleExact = 80m, MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m, BonusDefaultMoraleFromAffinityExact = 0m,
                    DeltaOverTimeTotalExact = 0m, DeltaInstantTotalExact = 0m
                },
                TheirMorale = new MoraleSideBreakdownDto
                {
                    EmpireIndex = 2, OpponentEmpireIndex = 1, MoraleExact = 35m, MaxMoraleExact = 100m,
                    DefaultMoraleExact = 50m, BonusDefaultMoraleFromAffinityExact = 0m,
                    DeltaOverTimeTotalExact = 0m, DeltaInstantTotalExact = 0m
                }
            };
            var supRes = LiveDiplomacyDetailsPanel.ReadAsync(warView, 1, 356, "2:war_support", null,
                (_, _, _) => Task.FromResult<DiplomaticDetailResponse?>(moraleResp), default).GetAwaiter().GetResult();
            Assert(supRes.Succeeded && supRes.Feedback.Contains("80", StringComparison.Ordinal),
                $"Expected `2:war_support` to render morale breakdown; got: {supRes.Feedback}");

            // (c) InspectionAndMetaToolHandler diplomacy routing
            var handler = new InspectionAndMetaToolHandler();
            var ctx = new ToolSessionContext(warView.Meta.Turn, warView.Meta.EmpireIndex, new(), null!, Batch2Manuals(), null!);
            var panelSpec = TurnToolCatalog.AllSpecs["view_panel"];

            // Inactive / disabled Congress -> concise panel, NEVER dumps Empire #0
            warView.Diplomacy.ExpansionActive = false;
            warView.Diplomacy.InternationalCongress = new InternationalVoteStateDto { SnapshotKnown = false };
            var congInactive = handler.ExecuteAsync(ctx, new(), panelSpec,
                new() { ["tab"] = "diplomacy", ["targetId"] = "congress" }, warView, default).GetAwaiter().GetResult();
            Assert(congInactive.Succeeded &&
                   congInactive.Feedback.Contains("## International Congress | T356 | E1", StringComparison.Ordinal) &&
                   congInactive.Feedback.Contains("Congress of Humankind is **permanently disabled** in this match (*Together We Rule* Diplomacy expansion is not active).", StringComparison.Ordinal) &&
                   !congInactive.Feedback.Contains("EmpireZeroSentinel", StringComparison.Ordinal) &&
                   !congInactive.Feedback.Contains("Empire #0", StringComparison.Ordinal),
                $"Inactive congress must return concise notice without Empire #0 dump:\n{congInactive.Feedback}");

            // Active Congress -> renders CongressPanel directly without Empire #0 dump
            warView.Diplomacy.ExpansionActive = true;
            warView.Diplomacy.InternationalCongress = CongressExample();
            var congActive = handler.ExecuteAsync(ctx, new(), panelSpec,
                new() { ["tab"] = "diplomacy", ["targetId"] = "CONGRESS" }, warView, default).GetAwaiter().GetResult();
            Assert(congActive.Succeeded &&
                   congActive.Feedback.Contains("## International Congress | T356 | E1", StringComparison.Ordinal) &&
                   congActive.Feedback.Contains("Active Civic Vote", StringComparison.Ordinal) &&
                   congActive.Feedback.Contains("CivicX", StringComparison.Ordinal) &&
                   !congActive.Feedback.Contains("EmpireZeroSentinel", StringComparison.Ordinal) &&
                   !congActive.Feedback.Contains("Empire #0", StringComparison.Ordinal),
                $"Active congress must render CongressPanel directly without Empire #0 dump:\n{congActive.Feedback}");

            // `2:war_score` & `2:war_support` route to LiveDiplomacyDetailsPanel (NOT UnknownDiplomacySelector / NOT Empire #0)
            var handlerWs = handler.ExecuteAsync(ctx, new(), panelSpec,
                new() { ["tab"] = "diplomacy", ["targetId"] = "2:war_score" }, warView, default).GetAwaiter().GetResult();
            Assert(!handlerWs.Succeeded && handlerWs.ErrorCode == "DiplomacyDetailUnavailable" &&
                   !handlerWs.Feedback.Contains("EmpireZeroSentinel", StringComparison.Ordinal),
                $"Offline `2:war_score` must route to LiveDiplomacyDetailsPanel (got {handlerWs.ErrorCode}: {handlerWs.Feedback})");

            var handlerSup = handler.ExecuteAsync(ctx, new(), panelSpec,
                new() { ["tab"] = "diplomacy", ["targetId"] = "2:war_support" }, warView, default).GetAwaiter().GetResult();
            Assert(!handlerSup.Succeeded && handlerSup.ErrorCode == "DiplomacyDetailUnavailable" &&
                   !handlerSup.Feedback.Contains("EmpireZeroSentinel", StringComparison.Ordinal),
                $"Offline `2:war_support` must route to LiveDiplomacyDetailsPanel (got {handlerSup.ErrorCode}: {handlerSup.Feedback})");

            // Invalid targetId -> explicit UnknownDiplomacySelector error, NEVER Empire #0 dump
            var bogus = handler.ExecuteAsync(ctx, new(), panelSpec,
                new() { ["tab"] = "diplomacy", ["targetId"] = "bogus_selector" }, warView, default).GetAwaiter().GetResult();
            Assert(!bogus.Succeeded &&
                   bogus.ErrorCode == "UnknownDiplomacySelector" &&
                   bogus.Feedback.Contains("ERROR [UnknownDiplomacySelector]: Unrecognized diplomacy targetId='bogus_selector'", StringComparison.Ordinal) &&
                   !bogus.Feedback.Contains("EmpireZeroSentinel", StringComparison.Ordinal) &&
                   !bogus.Feedback.Contains("Empire #0", StringComparison.Ordinal),
                $"Invalid diplomacy targetId must fail with UnknownDiplomacySelector:\n{bogus.Feedback}");

            // Valid numeric empireId filter still works cleanly
            var validNum = handler.ExecuteAsync(ctx, new(), panelSpec,
                new() { ["tab"] = "diplomacy", ["targetId"] = "2" }, warView, default).GetAwaiter().GetResult();
            Assert(validNum.Succeeded &&
                   validNum.Feedback.Contains("Carthaginians", StringComparison.Ordinal) &&
                   !validNum.Feedback.Contains("EmpireZeroSentinel", StringComparison.Ordinal),
                $"Valid numeric diplomacy targetId='2' must still filter cleanly:\n{validNum.Feedback}");
        });

        Run("Round02B-2: military/patrols and military/stealth_intel are distinct; late_war compacts Supplied/baseline rows while sub-selectors return full verbatim lists", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Settlements.Add(new SettlementCompleteState { SettlementGuid = 4100UL, Name = "Assur", Status = "City" });
            view.Military.OwnArmies.Add(new ArmyCompleteState
            {
                ArmyGuid = 7100UL, OwnerEmpireIndex = 0, Column = 12, Row = 8,
                Units = new List<UnitCompleteState>
                {
                    new() { UnitGuid = 8100UL, HealthRatio = 0.6f },
                    new() { UnitGuid = 8101UL, HealthRatio = 1.0f }
                }
            });

            var statuses = new List<EntityActiveStatusesDto>();
            for (int i = 1; i <= 25; i++)
            {
                statuses.Add(new EntityActiveStatusesDto
                {
                    EntityGuid = (ulong)(9000 + i),
                    EntityKind = "Unit",
                    Statuses = new List<ActiveStatusDto>
                    {
                        new()
                        {
                            DefinitionName = "Status_Unit_StartedAlliedTerritory",
                            LocalizedName = "Supplied",
                            CategoryName = "StatusCategory_Unit_StartedAlliedTerritory",
                            State = "Running",
                            RemainingTurns = int.MaxValue,
                            InitialDuration = int.MaxValue,
                            TurnWhenApplied = 300 + (i % 10)
                        }
                    }
                });
            }
            statuses.Add(new EntityActiveStatusesDto
            {
                EntityGuid = 7100UL,
                EntityKind = "Army",
                Statuses = new List<ActiveStatusDto>
                {
                    new()
                    {
                        DefinitionName = "Status_Army_SpyHunted",
                        LocalizedName = "Spy Hunted",
                        CategoryName = "Negative",
                        State = "Running",
                        RemainingTurns = 2,
                        InitialDuration = 4,
                        TurnWhenApplied = 354
                    }
                }
            });
            statuses.Add(new EntityActiveStatusesDto
            {
                EntityGuid = 9999UL,
                EntityKind = "Unit",
                Statuses = new List<ActiveStatusDto>
                {
                    new()
                    {
                        DefinitionName = "Status_Unit_StartedAlliedTerritory",
                        LocalizedName = "Supplied",
                        State = "TimedOut",
                        RemainingTurns = int.MaxValue,
                        InitialDuration = int.MaxValue,
                        TurnWhenApplied = 350
                    }
                }
            });

            var stealthList = new List<ArmyStealthDetailDto>
            {
                new()
                {
                    ArmyGuid = 7100UL, UncoveredCauseFlags = "StealthValueDepleted",
                    IsWatchingCity = true, IsDecoy = false, IsTrespassingFatal = false,
                    SpyHuntedDamageRatioExact = 0.25m, IsSpyHuntedFatal = false,

                }
            };
            for (int i = 1; i <= 5; i++)
            {
                stealthList.Add(new ArmyStealthDetailDto
                {
                    ArmyGuid = (ulong)(7100 + i), UncoveredCauseFlags = "None",
                    IsWatchingCity = false, IsDecoy = false, IsTrespassingFatal = false,
                    SpyHuntedDamageRatioExact = 0m, IsSpyHuntedFatal = false,

                });
            }

            var unitList = new List<UnitAttritionDetailDto>
            {
                new()
                {
                    UnitGuid = 8100UL, OwnerCollectionGuid = 7100UL, HitpointsExact = 60m,
                    TrespassingDamageExact = 10m, LostAtSeaDamageExact = 0m, SpyHuntDamageExact = 0m,
                    MoneyOnDisbandExact = 80m, IsStealthForBattle = false
                }
            };
            for (int i = 1; i <= 9; i++)
            {
                unitList.Add(new UnitAttritionDetailDto
                {
                    UnitGuid = (ulong)(8100 + i), OwnerCollectionGuid = (ulong)(7100 + (i % 5)),
                    HitpointsExact = 100m, TrespassingDamageExact = 0m, LostAtSeaDamageExact = 0m,
                    SpyHuntDamageExact = 0m, MoneyOnDisbandExact = 80m, IsStealthForBattle = false
                });
            }

            var survList = new List<SettlementSurveillanceDto>
            {
                new()
                {
                    SettlementGuid = 4100UL, IsManipulated = true, CrisisActive = true,
                    CrisisTurnsBeforeNextMigration = 2,
                    MilitiaSizeMultiplierExact = 1.25m, MilitiaVeterancyLevel = 1m, StealthDetectionFactorBonusExact = 0.5m
                }
            };
            for (int i = 1; i <= 4; i++)
            {
                survList.Add(new SettlementSurveillanceDto
                {
                    SettlementGuid = (ulong)(4100 + i), IsManipulated = false, CrisisActive = false,
                    MilitiaSizeMultiplierExact = 1m
                });
            }

            var distList = new List<DistrictCombatDetailDto>
            {
                new()
                {
                    SettlementGuid = 4100UL, DistrictGuid = 4200UL, TileIndex = 120,
                    FortificationHealthRatioExact = 0.75m, FortificationBonusExact = 10m,
                    AntiAirCombatStrengthExact = 70m, BombardmentDamageMultiplierExact = 0.5m,
                    HasTrainStation = true, AllowsShipping = false, IsHolySite = false, IsOwnedByViewer = true
                }
            };
            for (int i = 1; i <= 5; i++)
            {
                distList.Add(new DistrictCombatDetailDto
                {
                    SettlementGuid = 4100UL, DistrictGuid = (ulong)(4200 + i), TileIndex = 120 + i,
                    FortificationHealthRatioExact = 0m, FortificationBonusExact = 0m,
                    AntiAirCombatStrengthExact = 0m, BombardmentDamageMultiplierExact = 1m,
                    HasTrainStation = false, AllowsShipping = false, IsHolySite = false, IsOwnedByViewer = true,
                    DistrictStatus = "Normal", InactiveFlags = "None"
                });
            }

            view.LateWarTelemetry = new LateWarTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 120,
                OwnAirInfrastructure = new OwnAirInfrastructureDto { AirFieldsInProgressCount = 1, AirFieldsInProgressTileIndices = new List<int> { 55 } },
                TerritoryAirPatrols = new List<TerritoryAirPatrolDto>
                {
                    new() { TerritoryIndex = 12, PatrollingUnitCount = 2, OwnPatrollingUnitGuids = new List<ulong> { 901UL, 902UL }, ForeignPatrollingUnitCount = 0 }
                },
                OwnAgentCap = new AgentCapSummaryDto { AgentHardCap = 4m, AgentCountingTowardHardCap = 2m, OverallQueuedAgent = 0m },
                OwnStealthIntelSightings = new List<StealthIntelSightingDto> { new() { TileIndex = 310, Column = 5, Row = 6, EmpireIndex = 2 } },
                OwnArmyStatuses = statuses,
                OwnArmyStealthDetails = stealthList,
                OwnUnitAttritionDetails = unitList,
                OwnSettlementSurveillance = survList,
                DistrictCombatDetails = distList
            };

            // (a) patrols vs stealth_intel strictly disjoint
            var patrols = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "patrols", null);
            var stealth = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "stealth_intel", null);
            Assert(patrols.Succeeded && stealth.Succeeded && patrols.Feedback != stealth.Feedback,
                "military/patrols and military/stealth_intel must both succeed and produce distinct output.");
            Assert(patrols.Feedback.Contains("Air Infrastructure", StringComparison.Ordinal) &&
                   patrols.Feedback.Contains("Terr#12", StringComparison.Ordinal) &&
                   !patrols.Feedback.Contains("Agent Cap", StringComparison.Ordinal) &&
                   !patrols.Feedback.Contains("Stealth Intel Sightings", StringComparison.Ordinal) &&
                   !patrols.Feedback.Contains("Settlement Surveillance Alerts", StringComparison.Ordinal),
                $"military/patrols must contain only air infrastructure and patrols:\n{patrols.Feedback}");
            Assert(stealth.Feedback.Contains("Agent Cap & Stealth", StringComparison.Ordinal) &&
                   stealth.Feedback.Contains("Stealth Intel Sightings", StringComparison.Ordinal) &&
                   stealth.Feedback.Contains("Settlement Surveillance Alerts", StringComparison.Ordinal) &&
                   stealth.Feedback.Contains("armyId=7100", StringComparison.Ordinal) &&
                   !stealth.Feedback.Contains("Air Infrastructure", StringComparison.Ordinal) &&
                   !stealth.Feedback.Contains("Air Patrols", StringComparison.Ordinal),
                $"military/stealth_intel must contain only stealth/agent/surveillance telemetry:\n{stealth.Feedback}");

            // (b) Compact default late_war
            var compact = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war", null);
            Assert(compact.Succeeded &&
                   compact.Feedback.Contains("Supplied (permanent, State=Running): 25 Units", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("late_war:statuses", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("Unit `9025`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Spy Hunted (2/4t", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Unit `9999`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("5 armies without highlighted activity", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("9 undamaged zero-attrition units", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("Unit `8100`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("District `4200`", StringComparison.Ordinal) &&
                   compact.Feedback.Contains("5 rows without highlighted readings", StringComparison.Ordinal) &&
                   !compact.Feedback.Contains("FortBonus=0, AntiAir=0, BombardMult=1", StringComparison.Ordinal),
                $"Compact military/late_war summary mismatch:\n{compact.Feedback}");

            // (c) Granular full sub-selectors return every row verbatim
            Assert(LiveLateTelemetryPanel.IsLateTelemetrySelector("military", "late_war:statuses") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("military", "late_war:attrition") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("military", "late_war:stealth") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("military", "late_war:fortifications") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("military", "late_war:city:4100") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("military", "late_war:army:7100"),
                "All granular military late_war sub-selectors must be recognized.");

            var fullStatuses = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:statuses", null);
            Assert(fullStatuses.Succeeded &&
                   fullStatuses.Feedback.Contains("Unit `9001`", StringComparison.Ordinal) &&
                   fullStatuses.Feedback.Contains("Unit `9025`", StringComparison.Ordinal) &&
                   fullStatuses.Feedback.Contains("Army `7100`", StringComparison.Ordinal),
                $"late_war:statuses must return every entity verbatim:\n{fullStatuses.Feedback}");

            var fullAttr = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:attrition", null);
            var fullStealth = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:stealth", null);
            var fullFort = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:fortifications", null);
            var singleCity = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:city:4100", null);
            var singleArmy = LiveLateTelemetryPanel.ReadLateTelemetry(view, "military", "late_war:army:7100", null);
            Assert(fullAttr.Succeeded && fullAttr.Feedback.Contains("Unit `8109`", StringComparison.Ordinal) &&
                   fullStealth.Succeeded && fullStealth.Feedback.Contains("armyId=7105", StringComparison.Ordinal) &&
                   fullFort.Succeeded && fullFort.Feedback.Contains("District `4205`", StringComparison.Ordinal) &&
                   singleCity.Succeeded && singleCity.Feedback.Contains("Assur", StringComparison.Ordinal) && singleCity.Feedback.Contains("District `4205`", StringComparison.Ordinal) &&
                   singleArmy.Succeeded && singleArmy.Feedback.Contains("armyId=7100", StringComparison.Ordinal) && singleArmy.Feedback.Contains("Unit `8100`", StringComparison.Ordinal) && singleArmy.Feedback.Contains("Spy Hunted", StringComparison.Ordinal),
                "All granular military sub-selectors must render full targeted telemetry.");
        });

        Run("Round02B-3: economy/late_society compacts >=6 baseline territories while religion_faith, projects, transit:<Kind>, and transit:terr:<id> return targeted views", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            var faithDetails = new List<TerritoryFaithDetailDto>
            {
                new()
                {
                    TerritoryIndex = 1, FaithDefenceExact = 15m, CultureConversionExtraTurns = 0, CultureConversionExtraTurnsExact = 0m,
                    ReligionConversionExtraTurns = 0, ReligionConversionExtraTurnsExact = 0m, LastPollutionLevelApplied = -1,
                    CultureProducedByPollutionExact = 0m, FaithProducedByPollutionExact = 0m
                },
                new()
                {
                    TerritoryIndex = 2, FaithDefenceExact = 0m, CultureConversionExtraTurns = 0, CultureConversionExtraTurnsExact = 0m,
                    ReligionConversionExtraTurns = 0, ReligionConversionExtraTurnsExact = 0m, LastPollutionLevelApplied = 2,
                    CultureProducedByPollutionExact = -4m, FaithProducedByPollutionExact = 0m
                }
            };
            for (int i = 10; i < 20; i++)
            {
                faithDetails.Add(new TerritoryFaithDetailDto
                {
                    TerritoryIndex = i, FaithDefenceExact = 0m, CultureConversionExtraTurns = 0, CultureConversionExtraTurnsExact = 0m,
                    ReligionConversionExtraTurns = 0, ReligionConversionExtraTurnsExact = 0m, LastPollutionLevelApplied = -1,
                    CultureProducedByPollutionExact = 0m, FaithProducedByPollutionExact = 0m
                });
            }

            view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 356, SandboxFrame = 120,
                ReligionBarriersAndTerritories = new ReligionBarriersAndTerritoriesDto
                {
                    KnownBlockingEmpireIndices = new List<int> { 1 },
                    TerritoryFaithDetails = faithDetails
                },
                NationalProjectLiveBonuses = new List<NationalProjectBonusDto>
                {
                    new()
                    {
                        ProjectGuid = 8801UL, DefinitionName = "NationalProject_MarsColony",
                        NationalProjectFamily = "SpaceProgram", SuccessfulIterations = 2,
                        SuccessfulIterationsExact = 2m, BonusMoneyNetExact = 0m, BonusScienceNetExact = 30m
                    }
                },
                ExploredTransitLinks = new List<TransitLineDto>
                {
                    new() { TransitKind = "Trainline", LeftTerritoryIndex = 1, RightTerritoryIndex = 2, LeftEndpointTileIndex = 10, RightEndpointTileIndex = 20, TurnNumberAtFirstActivation = 200, NumberOfTradeRoad = 3, TransitConnexionFlags = "SameEmpire", PathResultStatus = "Success", PathStepCount = 4 },
                    new() { TransitKind = "SeaRoute", LeftTerritoryIndex = 2, RightTerritoryIndex = 3, LeftEndpointTileIndex = 21, RightEndpointTileIndex = 30, TurnNumberAtFirstActivation = 210, NumberOfTradeRoad = 1, TransitConnexionFlags = "Allied", PathResultStatus = "Success", PathStepCount = 6 },
                    new() { TransitKind = "AirRoute", LeftTerritoryIndex = 3, RightTerritoryIndex = 4, LeftEndpointTileIndex = 31, RightEndpointTileIndex = 40, TurnNumberAtFirstActivation = 320, NumberOfTradeRoad = 2, TransitConnexionFlags = "SameEmpire", PathResultStatus = "Success", PathStepCount = 2 }
                }
            };

            Assert(LiveLateTelemetryPanel.IsLateTelemetrySelector("economy", "religion_faith") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("economy", "projects") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("economy", "transit:Rail") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("economy", "transit:Sea") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("economy", "transit:Air") &&
                   LiveLateTelemetryPanel.IsLateTelemetrySelector("economy", "transit:terr:2"),
                "All new economy late-society sub-selectors must be recognized.");

            var lateSoc = LiveLateTelemetryPanel.ReadLateTelemetry(view, "economy", "late_society", null);
            Assert(lateSoc.Succeeded &&
                   lateSoc.Feedback.Contains("FaithDefence=`15`", StringComparison.Ordinal) &&
                   lateSoc.Feedback.Contains("LastPollLevel=`2`", StringComparison.Ordinal) &&
                   lateSoc.Feedback.Contains("10 baseline territories (FaithDefence=0, LastPollLevel=None (below L0)): Terr#[10, 11, 12, 13, 14, 15, 16, 17, 18, 19]", StringComparison.Ordinal) &&
                   lateSoc.Feedback.Contains("targetId=\"religion_faith\"", StringComparison.Ordinal) &&
                   lateSoc.Feedback.Contains("**[Trainline] (1)**", StringComparison.Ordinal),
                $"Compact economy/late_society mismatch:\n{lateSoc.Feedback}");

            var fullFaith = LiveLateTelemetryPanel.ReadLateTelemetry(view, "economy", "religion_faith", null);
            Assert(fullFaith.Succeeded &&
                   fullFaith.Feedback.Contains("`territory=10`", StringComparison.Ordinal) &&
                   fullFaith.Feedback.Contains("`territory=19`", StringComparison.Ordinal) &&
                   !fullFaith.Feedback.Contains("10 baseline territories", StringComparison.Ordinal),
                $"economy/religion_faith must render all territories verbatim:\n{fullFaith.Feedback}");

            var projects = LiveLateTelemetryPanel.ReadLateTelemetry(view, "economy", "projects", null);
            Assert(projects.Succeeded && projects.Feedback.Contains("NationalProject_MarsColony", StringComparison.Ordinal),
                $"economy/projects mismatch:\n{projects.Feedback}");

            var rail = LiveLateTelemetryPanel.ReadLateTelemetry(view, "economy", "transit:Rail", null);
            var sea = LiveLateTelemetryPanel.ReadLateTelemetry(view, "economy", "transit:Sea", null);
            var air = LiveLateTelemetryPanel.ReadLateTelemetry(view, "economy", "transit:Air", null);
            var terr2 = LiveLateTelemetryPanel.ReadLateTelemetry(view, "economy", "transit:terr:2", null);
            Assert(rail.Succeeded && rail.Feedback.Contains("[Trainline]", StringComparison.Ordinal) && !rail.Feedback.Contains("[SeaRoute]", StringComparison.Ordinal) && !rail.Feedback.Contains("[AirRoute]", StringComparison.Ordinal),
                $"economy/transit:Rail filter mismatch:\n{rail.Feedback}");
            Assert(sea.Succeeded && sea.Feedback.Contains("[SeaRoute]", StringComparison.Ordinal) && !sea.Feedback.Contains("[Trainline]", StringComparison.Ordinal),
                $"economy/transit:Sea filter mismatch:\n{sea.Feedback}");
            Assert(air.Succeeded && air.Feedback.Contains("[AirRoute]", StringComparison.Ordinal) && !air.Feedback.Contains("[Trainline]", StringComparison.Ordinal),
                $"economy/transit:Air filter mismatch:\n{air.Feedback}");
            Assert(terr2.Succeeded && terr2.Feedback.Contains("[Trainline]", StringComparison.Ordinal) && terr2.Feedback.Contains("[SeaRoute]", StringComparison.Ordinal) && !terr2.Feedback.Contains("[AirRoute]", StringComparison.Ordinal),
                $"economy/transit:terr:2 filter mismatch:\n{terr2.Feedback}");

            // Small fixture (<6 baseline territories) stays printed verbatim
            view.LateSocietyEconomy.ReligionBarriersAndTerritories.TerritoryFaithDetails = faithDetails.Where(t => t.TerritoryIndex >= 10 && t.TerritoryIndex < 13).ToList();
            string smallSoc = LateSocietyEconomyPanels.FormatLateTelemetry(view, view.LateSocietyEconomy);
            Assert(smallSoc.Contains("`territory=10`", StringComparison.Ordinal) &&
                   smallSoc.Contains("`territory=12`", StringComparison.Ordinal) &&
                   !smallSoc.Contains("baseline territories", StringComparison.Ordinal),
                $"Small (<6) baseline territory fixtures must stay verbatim:\n{smallSoc}");
        });

        Run("Round02B-4: rules/formulas prepends compact 1-line category count index when unfiltered and omits it when filtered", () =>
        {
            var view = BuildBaseEra1View();
            view.Meta.Turn = 356;
            view.Meta.GameId = "g-rules-2b";
            var rules = new MatchRulesSnapshotDto
            {
                GameId = "g-rules-2b",
                Formulas = new Dictionary<string, LiveRpnFormulaDto>
                {
                    ["Rpn_CombatA"] = new() { Key = "Rpn_CombatA", Category = "Combat", InfixFormula = "A + B" },
                    ["Rpn_CombatB"] = new() { Key = "Rpn_CombatB", Category = "Combat", InfixFormula = "C * 2" },
                    ["Rpn_EconA"] = new() { Key = "Rpn_EconA", Category = "Economy", InfixFormula = "X + 1" },
                    ["Rpn_EconB"] = new() { Key = "Rpn_EconB", Category = "Economy", InfixFormula = "X + 2" },
                    ["Rpn_EconC"] = new() { Key = "Rpn_EconC", Category = "Economy", InfixFormula = "X + 3" },
                    ["Rpn_Misc"] = new() { Key = "Rpn_Misc", Category = "", InfixFormula = "Z" }
                }
            };

            string all = CurrentRulesPanel.Format(view, rules, null, "formulas");
            string expectedIndex = "Categories: Combat (2), Economy (3), Other (1) — filter via `targetId=\"formulas:<category|keyword>\"`";
            int idxPos = all.IndexOf(expectedIndex, StringComparison.Ordinal);
            int firstHeaderPos = all.IndexOf("### Combat", StringComparison.Ordinal);
            Assert(idxPos >= 0 && firstHeaderPos > idxPos,
                $"Unfiltered rules/formulas must prepend category count index before formula groups:\n{all}");

            string filtered = CurrentRulesPanel.Format(view, rules, null, "formulas:Combat");
            Assert(filtered.Contains("Showing 2 of 6", StringComparison.Ordinal) &&
                   filtered.Contains("Rpn_CombatA", StringComparison.Ordinal) &&
                   !filtered.Contains("Rpn_EconA", StringComparison.Ordinal) &&
                   !filtered.Contains("Categories:", StringComparison.Ordinal),
                $"Filtered rules/formulas:Combat must omit unfiltered category index:\n{filtered}");
        });

        Run("Round02B-5: All Round 2B owned files stay <= 980 lines and within existing Cycle3C/3D/4A/5A caps", () =>
        {
            (string Path, int MaxLines)[] owned =
            {
                ("src/HumankindArena.Orchestrator/Tools/LiveDiplomacyDetailsPanel.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/LiveLateTelemetryPanel.cs", 980),
                ("src/HumankindArena.Orchestrator/Tools/InspectionAndMetaToolHandler.cs", 980),
                ("src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs", 650),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600),
                ("src/HumankindArena.CliHost/Panels/CurrentRulesPanel.Sections.cs", 900),
                ("src/HumankindArena.Orchestrator/Tests/DeepRound02BSelectorsAndCompactPanelsTests.cs", 980)
            };

            foreach (var (rel, cap) in owned)
            {
                Assert(V065FileExists(rel), $"Round 2B owned file missing: {rel}");
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"File {rel} has {lines} lines (cap {cap}).");
            }
        });
    }
}
