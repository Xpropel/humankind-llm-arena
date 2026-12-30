using System.Text.Json;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunCycle3DLateSocietyTests(Action<string, Action> Run)
    {
        Run("Cycle3D-1: LateSocietyEconomyModels DTOs preserve pure zero-defaults and exact JSON round-trip (null distinct from 0/false/negative)", () =>
        {
            var t = new LateSocietyEconomyTelemetryDto();
            Assert(t.ViewerEmpireIndex == null && t.Turn == null && t.SandboxFrame == null &&
                   t.ClimateAndTimeline == null && t.OsmosisCooldowns == null &&
                   t.RevolutionDetails == null && t.ReligionBarriersAndTerritories == null &&
                   t.CulturalProximity.Count == 0 && t.OwnSettlementCultureAndTrade.Count == 0 &&
                   t.NationalProjectLiveBonuses.Count == 0 && t.ExploredTransitLinks.Count == 0,
                "LateSocietyEconomyTelemetryDto must default all scalars/sections to null and lists empty.");

            var c = new ClimateAndTimelineDto();
            Assert(c.TimelineDefinitionName == null && c.StartingEraIndex == null && c.EndingEraIndex == null &&
                   c.GlobalEraIndex == null && c.IsPollutionDisabled == null && c.HasWorldPollutionStarted == null &&
                   c.AtmospherePollutionLevel == null && c.AtmosphericPollutionStatusCategoryName == null &&
                   c.AtmosphereWorldSizeFactorExact == null && c.WorldAtmospherePollutionStockExact == null &&
                   c.WorldAtmospherePollutionNetExact == null && c.HighestAtmospherePollutionLevelApplied == null &&
                   c.EndGamePollutionThresholdExact == null && c.MetEmpirePonctualPollutions.Count == 0,
                "ClimateAndTimelineDto must default all fields to null.");

            var s = new SettlementCultureTradeDto();
            Assert(s.SettlementGuid == null && s.CulturalOsmosisScoreExact == null && s.OsmosisPerTurnMultiplierExact == null &&
                   s.OwnerCulturalInfluenceRatioExact == null && s.ForeignCulturalInfluenceRatioExact == null &&
                   s.CultureConversionModifierExact == null && s.ReligionConversionModifierExact == null &&
                   s.MoneyGainPerTradeRoadExact == null && s.LandTradeRoadsCount == null && s.NavalTradeRoadsCount == null &&
                   s.PollutionFromForestCutExact == null && s.PollutionPerForestCutExact == null &&
                   s.EmpireWideConstructionProductionBoostExact == null,
                "SettlementCultureTradeDto must default all measurements to null.");

            var r = new EmpireRevolutionDetailDto();
            var tf = new TerritoryFaithDetailDto();
            var np = new NationalProjectBonusDto();
            var tr = new TransitLineDto();
            Assert(r.EmpireRevolutionDefinitionName == null && r.IsInRevolution == null && r.RevolutionPointStockExact == null &&
                   r.RevolutionPointNetExact == null && r.RevolutionTimer == null && r.ReformationRemainingTurns == null &&
                   r.ReformationFollowerPercentExact == null &&
                   tf.TerritoryIndex == null && tf.FaithDefenceExact == null && tf.CultureConversionExtraTurns == null &&
                   tf.ReligionConversionExtraTurns == null && tf.LastPollutionLevelApplied == null &&
                   tf.CultureProducedByPollutionExact == null && tf.FaithProducedByPollutionExact == null &&
                   np.ProjectGuid == null && np.DefinitionName == null && np.SuccessfulIterations == null &&
                   np.BonusMoneyNetExact == null && np.BonusScienceNetExact == null &&
                   tr.TransitKind == null && tr.LeftTerritoryIndex == null && tr.RightTerritoryIndex == null &&
                   tr.LeftEndpointTileIndex == null && tr.RightEndpointTileIndex == null &&
                   tr.TurnNumberAtFirstActivation == null && tr.NumberOfTradeRoad == null &&
                   tr.TransitConnexionFlags == null && tr.PathResultStatus == null && tr.PathStepCount == null,
                "Revolution, TerritoryFaith, NationalProject, and Transit DTOs must default all fields to null.");

            var req = new NativeExtraQueryRequest();
            var resp = new NativeExtraQueryResponse();
            Assert(req.Viewer == null && req.Turn == null && req.Kind == null && req.SettlementGuid == null &&
                   req.AgreementLevel == null && req.TileIndex == null && req.BattleGuid == null &&
                   resp.Succeeded == null && resp.SandboxFrame == null && resp.RequestStatus == null &&
                   resp.DiplomaticAbility == null && resp.ConstructibleUnlock == null &&
                   resp.WorldPosition == null && resp.BattlePosition == null,
                "NativeExtraQueryRequest/Response must default all fields to null.");

            var populated = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 0, Turn = 0, SandboxFrame = 12,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    StartingEraIndex = 0, GlobalEraIndex = 0, IsPollutionDisabled = false,
                    HasWorldPollutionStarted = false, AtmospherePollutionLevel = 0,
                    WorldAtmospherePollutionNetExact = -1.25m, HighestAtmospherePollutionLevelApplied = 0
                },
                RevolutionDetails = new EmpireRevolutionDetailDto
                {
                    IsInRevolution = false, RevolutionPointStockExact = 0m, RevolutionPointNetExact = -2.5m,
                    RevolutionTimer = null, ReformationRemainingTurns = 0
                }
            };
            var rt = JsonSerializer.Deserialize<LateSocietyEconomyTelemetryDto>(JsonSerializer.Serialize(populated));
            Assert(rt != null && rt.ViewerEmpireIndex == 0 && rt.Turn == 0 &&
                   rt.ClimateAndTimeline?.IsPollutionDisabled == false &&
                   rt.ClimateAndTimeline?.WorldAtmospherePollutionNetExact == -1.25m &&
                   rt.ClimateAndTimeline?.EndGamePollutionThresholdExact == null &&
                   rt.RevolutionDetails?.IsInRevolution == false &&
                   rt.RevolutionDetails?.RevolutionPointNetExact == -2.5m &&
                   rt.RevolutionDetails?.RevolutionTimer == null &&
                   rt.RevolutionDetails?.ReformationRemainingTurns == 0,
                "JSON round-trip must preserve 0, false, negative exact values, and null distinctly.");
        });

        Run("Cycle3D-2: NativeExtrasChecks enforces seat-safety, agreement validation, own-settlement ownership, FoW/battle visibility, and frame monotonicity", () =>
        {
            var view = Cycle3DBuildView(seat: 2, frame: 50);

            Assert(NativeExtrasChecks.IsKnownKind(NativeExtrasChecks.DiplomaticAbilityKind) &&
                   NativeExtrasChecks.IsKnownKind(NativeExtrasChecks.ConstructibleUnlockKind) &&
                   NativeExtrasChecks.IsKnownKind(NativeExtrasChecks.WorldPositionKind) &&
                   NativeExtrasChecks.IsKnownKind(NativeExtrasChecks.BattlePositionKind) &&
                   !NativeExtrasChecks.IsKnownKind("bogus"),
                "IsKnownKind must recognize only the 4 Part B kinds.");

            Assert(NativeExtrasChecks.IsSeatSafeKind(NativeExtrasChecks.DiplomaticAbilityKind) &&
                   NativeExtrasChecks.IsSeatSafeKind(NativeExtrasChecks.ConstructibleUnlockKind) &&
                   !NativeExtrasChecks.IsSeatSafeKind(NativeExtrasChecks.WorldPositionKind) &&
                   !NativeExtrasChecks.IsSeatSafeKind(NativeExtrasChecks.BattlePositionKind),
                "world_position and battle_position must fail IsSeatSafeKind (proven LocalEmpire-bound in IL).");

            Assert(NativeExtrasChecks.TryResolveAgreementPair(view.Diplomacy.AgreementCatalog,"Information", 6, null, out string cat1, out int lv1, out string name1) &&
                   cat1 == "Information" && lv1 == 6 && name1 == "ScientificAgreement",
                "Information:6 must resolve to ScientificAgreement.");
            Assert(NativeExtrasChecks.TryResolveAgreementPair(view.Diplomacy.AgreementCatalog,null, null, "CulturalAgreement", out string cat2, out int lv2, out string name2) &&
                   cat2 == "Cultural" && lv2 == 5 && name2 == "CulturalAgreement",
                "Unique ability name CulturalAgreement must resolve to Cultural:5.");
            Assert(!NativeExtrasChecks.TryResolveAgreementPair(view.Diplomacy.AgreementCatalog,"Information", 0, null, out _, out _, out _) &&
                   !NativeExtrasChecks.TryResolveAgreementPair(view.Diplomacy.AgreementCatalog,"Information", 8, null, out _, out _, out _) &&
                   !NativeExtrasChecks.TryResolveAgreementPair(view.Diplomacy.AgreementCatalog,"Cultural", 5, "ScientificAgreement", out _, out _, out _),
                "Unknown/Count/mismatched agreement pairs must fail closed.");

            Assert(NativeExtrasChecks.CanInspectWorldPositionTile(view, 10) &&
                   !NativeExtrasChecks.CanInspectWorldPositionTile(view, 11) &&
                   !NativeExtrasChecks.CanInspectWorldPositionTile(view, 9999),
                "World position FoW guard must accept LiveVisible tile 10 and reject ExploredFogged tile 11 / unexplored.");
            Assert(NativeExtrasChecks.CanInspectBattlePositionTile(view, 7001UL, 10) &&
                   !NativeExtrasChecks.CanInspectBattlePositionTile(view, 7001UL, 11) &&
                   !NativeExtrasChecks.CanInspectBattlePositionTile(view, 9999UL, 10),
                "Battle position guard must require visible active battle and LiveCell arena tile.");

            var wpReq = Cycle3DBaseReq(NativeExtrasChecks.WorldPositionKind);
            wpReq.TileIndex = 10;
            var bpReq = Cycle3DBaseReq(NativeExtrasChecks.BattlePositionKind);
            bpReq.BattleGuid = 7001UL;
            bpReq.TileIndex = 10;
            Assert(!NativeExtrasChecks.CanQuery(view, wpReq) && !NativeExtrasChecks.CanQuery(view, bpReq),
                "CanQuery must reject seat-unsafe world_position and battle_position kinds.");

            var dipReq = Cycle3DBaseReq(NativeExtrasChecks.DiplomaticAbilityKind);
            dipReq.AgreementCategory = "Information";
            dipReq.AgreementLevel = 6;
            Assert(NativeExtrasChecks.CanQuery(view, dipReq), "Valid diplomatic_ability request must pass CanQuery.");

            var afterView = Cycle3DBuildView(seat: 2, frame: 52);
            var dipResp = new NativeExtraQueryResponse
            {
                Selection = dipReq, SandboxFrame = 52, Succeeded = true, RequestStatus = "Completed",
                DiplomaticAbility = new DiplomaticAbilityEffectPreviewDto
                {
                    AgreementCategory = "Information", AgreementLevel = 6, AgreementLevelName = "ScientificAgreement",
                    SimpleEffectLines = { "+5% Science on shared tech" }
                }
            };
            Assert(NativeExtrasChecks.SafeResponse(view, afterView, dipReq, dipResp),
                "Valid diplomatic_ability response with monotonic frame must pass SafeResponse.");

            VerifyDynamicAgreementLookup(view,afterView,dipReq,dipResp);
            dipResp.SandboxFrame = 51;
            Assert(!NativeExtrasChecks.SafeResponse(view, afterView, dipReq, dipResp),
                "Response SandboxFrame < after.Meta.SandboxFrame must be rejected.");
            dipResp.SandboxFrame = 52;

            dipResp.WorldPosition = new WorldPositionEvaluationPreviewDto { TileIndex = 10 };
            Assert(!NativeExtrasChecks.SafeResponse(view, afterView, dipReq, dipResp),
                "Response with WorldPosition populated must fail SafeResponse.");
            dipResp.WorldPosition = null;

            var ownUnlockReq = Cycle3DBaseReq(NativeExtrasChecks.ConstructibleUnlockKind);
            ownUnlockReq.SettlementGuid = 501UL;
            ownUnlockReq.ConstructibleName = "Extension_Base_Science";
            Assert(NativeExtrasChecks.CanQuery(view, ownUnlockReq), "Own settlement constructible_unlock must pass CanQuery.");

            var foreignUnlockReq = Cycle3DBaseReq(NativeExtrasChecks.ConstructibleUnlockKind);
            foreignUnlockReq.SettlementGuid = 999UL;
            foreignUnlockReq.ConstructibleName = "Extension_Base_Science";
            Assert(!NativeExtrasChecks.CanQuery(view, foreignUnlockReq), "Foreign settlement constructible_unlock must fail CanQuery.");

            var empireUnlockReq = Cycle3DBaseReq(NativeExtrasChecks.ConstructibleUnlockKind);
            empireUnlockReq.ConstructibleName = "Extension_Base_Science";
            Assert(NativeExtrasChecks.CanQuery(view, empireUnlockReq), "Empire-scoped constructible_unlock without SettlementGuid must pass CanQuery.");

            var unlockResp = new NativeExtraQueryResponse
            {
                Selection = ownUnlockReq, SandboxFrame = 52, Succeeded = true, RequestStatus = "Completed",
                ConstructibleUnlock = new ConstructibleUnlockPreviewDto
                {
                    SettlementGuid = 501UL, ConstructibleName = "Extension_Base_Science",
                    FailureFlags = "LockedByTechnology", IsUnlocked = false
                }
            };
            Assert(NativeExtrasChecks.SafeResponse(view, afterView, ownUnlockReq, unlockResp),
                "Own settlement constructible_unlock response must pass SafeResponse.");

            afterView.Settlements.Clear();
            Assert(!NativeExtrasChecks.SafeResponse(view, afterView, ownUnlockReq, unlockResp),
                "Lost settlement ownership between before and after must fail SafeResponse.");
        });

        Run("Cycle3D-3: LateSocietyEconomyPanels formats all late-game telemetry sections and Part B query payloads with exact values and null=unknown", () =>
        {
            var view = Cycle3DBuildView(seat: 2, frame: 50);
            var telemetry = new LateSocietyEconomyTelemetryDto
            {
                ViewerEmpireIndex = 2, Turn = 140, SandboxFrame = 50,
                ClimateAndTimeline = new ClimateAndTimelineDto
                {
                    TimelineDefinitionName = "Timeline_Default", StartingEraIndex = 0, EndingEraIndex = 6, GlobalEraIndex = 5,
                    IsPollutionDisabled = false, HasWorldPollutionStarted = true, AtmospherePollutionLevel = 2,
                    AtmosphericPollutionStatusCategoryName = "AtmospherePollution", AtmosphereWorldSizeFactorExact = 1.5m,
                    WorldAtmospherePollutionStockExact = 420.25m, WorldAtmospherePollutionNetExact = 18.5m,
                    HighestAtmospherePollutionLevelApplied = 2, EndGamePollutionThresholdExact = 10000m,
                    MetEmpirePonctualPollutions = { new() { EmpireIndex = 2, Turn = 140, PollutionAmountExact = 50m, SourceName = "Nuclear" } }
                },
                CulturalProximity = { new() { OtherEmpireIndex = 3, ProximityDefinitionName = "CulturalProximity_Close", ProximityValueExact = 0.75m } },
                OwnSettlementCultureAndTrade =
                {
                    new()
                    {
                        SettlementGuid = 501UL, CulturalOsmosisScoreExact = 12.5m, OsmosisPerTurnMultiplierExact = 1.25m,
                        OwnerCulturalInfluenceRatioExact = 0.8m, ForeignCulturalInfluenceRatioExact = 0.2m,
                        CultureConversionModifierExact = -0.1m, ReligionConversionModifierExact = 0m,
                        MoneyGainPerTradeRoadExact = 4m, LandTradeRoadsCount = 3, LandTradeRoadsCountExact = 3m,
                        NavalTradeRoadsCount = 0, NavalTradeRoadsCountExact = 0m,
                        PollutionFromForestCutExact = 5m, PollutionPerForestCutExact = 2.5m,
                        EmpireWideConstructionProductionBoostExact = 0.15m
                    }
                },
                OsmosisCooldowns = new OsmosisCooldownsDto
                {
                    TechnologyCooldowns = { new() { ItemName = "Tech_Era5_Electricity", RemainingTurns = 4 } }
                },
                RevolutionDetails = new EmpireRevolutionDetailDto
                {
                    EmpireRevolutionDefinitionName = "Revolution_Default", IsInRevolution = false,
                    RevolutionPointStockExact = 0m, RevolutionPointNetExact = -1m,
                    RevolutionTimer = null, ReformationRemainingTurns = 3, ReformationFollowerPercentExact = 0.625m
                },
                ReligionBarriersAndTerritories = new ReligionBarriersAndTerritoriesDto
                {
                    KnownBlockingEmpireIndices = { 3 },
                    TerritoryFaithDetails =
                    {
                        new()
                        {
                            TerritoryIndex = 7, FaithDefenceExact = 12m, CultureConversionExtraTurns = 2,
                            CultureConversionExtraTurnsExact = 2m, ReligionConversionExtraTurns = 0,
                            ReligionConversionExtraTurnsExact = 0m, LastPollutionLevelApplied = 1,
                            CultureProducedByPollutionExact = -3m, FaithProducedByPollutionExact = -1.5m
                        }
                    }
                },
                NationalProjectLiveBonuses =
                {
                    new()
                    {
                        ProjectGuid = 8801UL, DefinitionName = "NationalProject_MarsColony",
                        NationalProjectFamily = "SpaceProgram", SuccessfulIterations = 2,
                        SuccessfulIterationsExact = 2m, BonusMoneyNetExact = 0m, BonusScienceNetExact = 25.5m
                    }
                },
                ExploredTransitLinks =
                {
                    new()
                    {
                        TransitKind = "Trainline", LeftTerritoryIndex = 7, RightTerritoryIndex = 8,
                        LeftEndpointTileIndex = 10, RightEndpointTileIndex = 11,
                        TurnNumberAtFirstActivation = 132, NumberOfTradeRoad = 2,
                        TransitConnexionFlags = "SameEmpire|AttachedToCity", PathResultStatus = "Success", PathStepCount = 4
                    }
                }
            };

            string panel = LateSocietyEconomyPanels.FormatLateTelemetry(view, telemetry);
            Assert(panel.Contains("Timeline_Default", StringComparison.Ordinal) &&
                   panel.Contains("Stock=`420.25`", StringComparison.Ordinal) &&
                   panel.Contains("Source=`Nuclear`", StringComparison.Ordinal) &&
                   panel.Contains("CulturalProximity_Close", StringComparison.Ordinal) &&
                   panel.Contains("TradeRoads(Land=`3`[3], Naval=`0`[0])", StringComparison.Ordinal) &&
                   panel.Contains("Tech_Era5_Electricity`=4t", StringComparison.Ordinal) &&
                   panel.Contains("InRevolution=`false`", StringComparison.Ordinal) &&
                   panel.Contains("Timer=`unknown`", StringComparison.Ordinal) &&
                   panel.Contains("ReformationRemainingTurns=`3`", StringComparison.Ordinal) &&
                   panel.Contains("Known Empires Blocking Beliefs Propagation**: E3", StringComparison.Ordinal) &&
                   panel.Contains("FaithDefence=`12`", StringComparison.Ordinal) &&
                   panel.Contains("NationalProject_MarsColony", StringComparison.Ordinal) &&
                   panel.Contains("BonusScienceNet=`+25.5`", StringComparison.Ordinal) &&
                   panel.Contains("[Trainline]", StringComparison.Ordinal) &&
                   panel.Contains("Steps=`4`", StringComparison.Ordinal),
                "Late telemetry panel must render all sections with exact values and null=unknown. Got:\n" + panel);

            string failText = LateSocietyEconomyPanels.FormatExtraQuery(view, new NativeExtraQueryResponse
            {
                Selection = new NativeExtraQueryRequest { Kind = NativeExtrasChecks.WorldPositionKind, TileIndex = 10 },
                Succeeded = false, RequestStatus = NativeExtrasChecks.StatusSeatUnsafeHandlerUnsupported
            });
            Assert(failText.Contains("ERROR [NativeExtraQueryFailed]", StringComparison.Ordinal) &&
                   failText.Contains("SeatUnsafeHandlerUnsupported", StringComparison.Ordinal) &&
                   !failText.Contains("MoveCost=", StringComparison.Ordinal),
                "Rejected seat-unsafe extra query must render explicit error without fabricated tile stats.");

            string dipText = LateSocietyEconomyPanels.FormatExtraQuery(view, new NativeExtraQueryResponse
            {
                Selection = new NativeExtraQueryRequest { Kind = NativeExtrasChecks.DiplomaticAbilityKind },
                SandboxFrame = 50, Succeeded = true, RequestStatus = "Completed",
                DiplomaticAbility = new DiplomaticAbilityEffectPreviewDto
                {
                    AgreementCategory = "Information", AgreementLevel = 6, AgreementLevelName = "ScientificAgreement",
                    SimpleEffectLines = { "+5% Science" }
                }
            });
            Assert(dipText.Contains("ScientificAgreement", StringComparison.Ordinal) &&
                   dipText.Contains("+5% Science", StringComparison.Ordinal) &&
                   dipText.Contains("Read-only native preview", StringComparison.Ordinal),
                "DiplomaticAbility preview panel must render exact engine lines.");

            string unlockText = LateSocietyEconomyPanels.FormatExtraQuery(view, new NativeExtraQueryResponse
            {
                Selection = new NativeExtraQueryRequest { Kind = NativeExtrasChecks.ConstructibleUnlockKind },
                SandboxFrame = 50, Succeeded = true, RequestStatus = "Completed",
                ConstructibleUnlock = new ConstructibleUnlockPreviewDto
                {
                    SettlementGuid = 501UL, ConstructibleName = "Extension_Base_Science",
                    FailureFlags = "None", IsUnlocked = true
                }
            });
            Assert(unlockText.Contains("Extension_Base_Science", StringComparison.Ordinal) &&
                   unlockText.Contains("IsUnlocked**: `true`", StringComparison.Ordinal) &&
                   unlockText.Contains("FailureFlags**: `None`", StringComparison.Ordinal),
                "ConstructibleUnlock preview panel must render exact flags and unlocked state.");
        });

        Run("Cycle3D-4: Source hygiene — zero LocalEmpire, zero banned UI snapshots, zero EffectMapper in extractors or Society partial, and strict file line caps", () =>
        {
            string[] bannedSnapshots =
            {
                "AllSettlementsWindowSnapshot", "ReligionUISnapshot", "DiplomaticSnapshot", "SettlementCursorSnapshot",
                "ArmyCursorSnapshot", "DiplomaticCursorSnapshot", "MinorPatronageSnapshot", "TechnologyScreenSnapshot",
                "CivilizationEvolutionsScreenSnapshot", "ArtificialWondersSnapshot"
            };

            string extractor = V065Code("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs");
            string previews = V065Code("src/HumankindLLMBridge/Orders/NativeExtrasPreviews.cs");
            string checks = V065Code("src/PlayerScope/BridgeGuard/NativeExtrasChecks.cs");
            string socDef = V065Code("src/HumankindLLMBridge/DefinitionInspector.Society.cs");

            foreach (string banned in bannedSnapshots)
            {
                Assert(!extractor.Contains(banned, StringComparison.Ordinal) &&
                       !previews.Contains(banned, StringComparison.Ordinal) &&
                       !socDef.Contains(banned, StringComparison.Ordinal),
                    $"Cycle 3D Bridge file must never reference banned UI snapshot `{banned}`.");
            }

            Assert(!extractor.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !previews.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase) &&
                   !socDef.Contains("LocalEmpire", StringComparison.OrdinalIgnoreCase),
                "Cycle 3D Bridge code must never contain LocalEmpire references.");

            foreach (string forbidden in new[] { "EffectMapper", "DefinitionInspector", "DefinitionEffectCache", "inspect_definition" })
                Assert(!extractor.Contains(forbidden, StringComparison.Ordinal),
                    $"LateSocietyEconomyExtractor must never reference `{forbidden}`.");

            Assert(!socDef.Contains("EffectMapper", StringComparison.Ordinal),
                "DefinitionInspector.Society.cs must never reference EffectMapper (Batch 3 adapter allow-list).");

            Assert(extractor.Contains("using Math = System.Math;", StringComparison.Ordinal) &&
                   extractor.Contains("PoolAllocationIndex != slot", StringComparison.Ordinal) &&
                   extractor.Contains("KnowsMajor(", StringComparison.Ordinal) &&
                   extractor.Contains("IsPositionExploredFor(", StringComparison.Ordinal) &&
                   extractor.Contains("IsPositionVisibleFor(", StringComparison.Ordinal),
                "LateSocietyEconomyExtractor must enforce Math alias, PoolAllocationIndex == slot, KnowsMajor, and FoW checks.");

            Assert(previews.Contains("using Math = System.Math;", StringComparison.Ordinal) &&
                   !previews.Contains("new RequestWorldPositionEvaluation", StringComparison.Ordinal) &&
                   !previews.Contains("new RequestBattleWorldPositionEvaluation", StringComparison.Ordinal) &&
                   previews.Contains("new WorkingEffectEvaluation()", StringComparison.Ordinal) &&
                   previews.Contains("NativeExtrasChecks.SafeResponse(", StringComparison.Ordinal) &&
                   previews.Contains("SnapshotSyncHook.MatchesLoad(", StringComparison.Ordinal),
                "NativeExtrasPreviews must never wire LocalEmpire-bound requests and must enforce main-thread pre-allocation + SafeResponse.");

            Assert(!checks.Contains("Amplitude.", StringComparison.Ordinal) &&
                   !checks.Contains("view_panel", StringComparison.Ordinal) &&
                   !checks.Contains("inspect_definition", StringComparison.Ordinal),
                "NativeExtrasChecks must stay pure BridgeGuard (zero engine types, zero tool names).");

            var caps = new (string Path, int MaxLines)[]
            {
                ("src/HumankindArena.Contracts/LateSocietyEconomyModels.cs", 850),
                ("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs", 800),
                ("src/PlayerScope/BridgeGuard/NativeExtrasChecks.cs", 400),
                ("src/HumankindLLMBridge/Orders/NativeExtrasPreviews.cs", 750),
                ("src/HumankindLLMBridge/DefinitionInspector.cs", 850),
                ("src/HumankindLLMBridge/DefinitionInspector.Society.cs", 850),
                ("src/HumankindArena.CliHost/Panels/LateSocietyEconomyPanels.cs", 600),
                ("src/HumankindArena.Orchestrator/Tests/Cycle3DLateSocietyTests.cs", 450)
            };
            foreach (var (rel, cap) in caps)
            {
                int lines = V065LineCount(rel);
                Assert(lines > 0 && lines <= cap, $"{rel} line count {lines} exceeds cap {cap}.");
            }
        });
    }

    private static EmpireCompleteHumanView Cycle3DBuildView(int seat, int frame)
    {
        var v = new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                EmpireIndex = seat, NumberOfMajorEmpires = 4, GameId = "game-3d", LoadId = "load-3d",
                Turn = 140, SandboxFrame = frame, WorldWidth = 64, WorldHeight = 32, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = seat, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = 3, IsSelf = false, IsAlive = true }
                }
            }
        };
        v.Diplomacy.AgreementCatalog=[new(){Category="Information",Level=6,Ability="ScientificAgreement"},
            new(){Category="Cultural",Level=5,Ability="CulturalAgreement"},
            new(){Category="Additional",Level=27,Ability="NewLevel"}];
        v.Settlements.Add(new SettlementCompleteState { SettlementGuid = 501UL, Name = "Babylon", Status = "City", MainTerritoryIndex = 7 });
        v.Map.HexTilesIncluded = true;
        v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 7, Name = "Babylonia", OwnerEmpireIndex = seat });
        v.Map.ExploredTerritories.Add(new TerritoryCompleteState { TerritoryIndex = 8, Name = "Assyria", OwnerEmpireIndex = seat });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 10, Column = 10, Row = 0, TerritoryIndex = 7, VisibilityState = "LiveVisible" });
        v.Map.ExploredHexTiles.Add(new HexTileCompleteState { TileIndex = 11, Column = 11, Row = 0, TerritoryIndex = 8, VisibilityState = "ExploredFogged" });
        v.Military.ActiveBattles.Add(new BattleCompleteState
        {
            BattleGuid = 7001UL, IsFinished = false, BattleState = "ContenderRound",
            AttackerEmpireIndex = seat, DefenderEmpireIndex = 3, BattleTileIndex = 10,
            ViewerTurn = new BattleViewerTurnDto
            {
                EmpireIndex = seat, BattleState = "ContenderRound",
                VisibleArenaTiles = new List<int> { 10, 11 }
            }
        });
        return v;
    }

    private static NativeExtraQueryRequest Cycle3DBaseReq(string kind) => new()
    {
        Viewer = 2, GameId = "game-3d", LoadId = "load-3d", Turn = 140, Kind = kind
    };
}
