using System.Collections;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Offline replay verifier for the 36 pinned historical frames (8 sealed SR15..SR26 runs, 370 fields).
/// Historical replay results NEVER count as same-version live coverage.
/// </summary>
public static class HistoricalRegression36
{
    public const string SchemaVersion = "PlayerDataAudit-HistoricalRegression36-v1";
    public const int ExpectedRunCount = 8;
    public const int ExpectedFrameCount = 36;
    public const int ExpectedFieldCount = 370;
    public const int ExpectedNonTrivialBaseline = 328;

    private static readonly string[] RequiredRunKeys = new[]
    {
        "20261223_022459", "20261222_192528", "20261221_040515", "20261221_064253",
        "20261222_140825", "20261222_025604", "20261222_224459", "20261221_195246"
    };

    private static readonly JsonSerializerOptions ReportJsonOptions = new() { WriteIndented = true };

    private sealed record GoldenFrame(
        string RunKey, string Revision, bool IsTurnOpening, int Seq, int Seat, int Turn, int SandboxFrame,
        string Sha256Upper, string RelativePath, int ExpectedNonTrivial, string FieldsCsv);

    private sealed class FieldProof
    {
        public int Matched, NotNull, Scalars, Same, Arrays, Sizes, Floats, FloatRoundtrip;
        public bool NonTrivial;
        public bool IsVerified => Matched > 0 && Matched == NotNull && Scalars == Same && Arrays == Sizes;
    }

    private sealed record FrameResult(
        string RunKey, string Revision, bool IsTurnOpening, int Seq, int Seat, int Turn, int SandboxFrame,
        string RelativePath, string ExpectedSha256, string? ObservedSha256, bool ShaOk, bool ScopeOk,
        bool Deserialized, bool BoundaryOk, string? BoundaryError, string? BridgeVersion,
        int FieldsExpected, int FieldsVerified, int NonTrivialObserved, List<string> FailedFields);

    private sealed record RunSummary(
        string RunKey, string Revision, string? Status, string? FolderName,
        int FramesExpected, int FramesPassed, int FieldsExpected, int FieldsVerified,
        int BoundaryViolations, List<string> BridgeVersions);

    private sealed record RegressionReport(
        string Schema, bool Passed, bool HistoricalReplayOnly, bool CountsAsSameVersionLiveCoverage,
        string? CurrentBridgeVersion, int RunsExpected, int RunsChecked, int FramesExpected, int FramesChecked,
        int FramesPassed, int TurnOpeningFrames, int ActionViewFrames, int ShaVerified, int ShaMismatches,
        int DeserializationFailures, int BoundaryViolations, int FieldsExpected, int FieldsVerified,
        int NonTrivialFieldsObserved, string ArchiveRoot,
        List<RunSummary> RunSummaries, List<FrameResult> FrameResults, List<string> Errors);

    private sealed class HostAssemblyContext(string binDir) : AssemblyLoadContext("HistoricalRegression36Host", isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName assemblyName) =>
            !string.IsNullOrEmpty(assemblyName.Name) && File.Exists(Path.Combine(binDir, assemblyName.Name + ".dll"))
                ? LoadFromAssemblyPath(Path.Combine(binDir, assemblyName.Name + ".dll")) : null;
    }

    private sealed record LoadedHost(HostAssemblyContext Context, Type ViewType, MethodInfo BoundaryCheck, string? CurrentReleaseVersion);

    private static readonly GoldenFrame[] GoldenFrames = new GoldenFrame[]
    {
        new("20261223_022459", "SR26", false, 50, 0, 356, 110, "1A98628EDBF0A792743B86F9D596C4AEF4D7E61211634549D2F49A0C46F7DE9E", "action_views/T0356_E0_seq0050_post_settle.json", 4, "DiplomaticPropositionDto.Bribe;DiplomaticPropositionDto.BribeExact;EmbassyConflictDto.Agreement;MajorDiplomaticRelationDto.PendingAgreementProposition"),
        new("20261223_022459", "SR26", true, 1, 0, 356, 35, "B564C989EDB61D733DEBB49E025371F1361F7C2481545F6F3C27855EAEB48A34", "turns/turn_0356/empire_0/human_view.json.gz", 30, "EmbassyConflictDto.ExternalSubState;EmbassyConflictDto.KnownPartnerLiege;GrievanceDto.OriginalOffenderEmpireIndex;KnownOccupiedCityDto.Name;KnownOccupiedCityDto.OccupierEmpireIndex;KnownOccupiedCityDto.SettlementGuid;KnownOccupiedCityDto.TerritoryIndex;MilitaryCompleteState.AirportUseOilPrerequisite;OwnAirInfrastructureDto.UseAirportResourceAccess;SquadronCompleteState.AttackRange;SquadronCompleteState.Column;SquadronCompleteState.CombatStrength;SquadronCompleteState.CombatStrengthExact;SquadronCompleteState.HealthRatio;SquadronCompleteState.LeaderUnitDefinitionName;SquadronCompleteState.Name;SquadronCompleteState.OwnerEmpireIndex;SquadronCompleteState.Row;SquadronCompleteState.SquadronGuid;SquadronCompleteState.SquadronState;SquadronCompleteState.TerritoryIndex;SquadronCompleteState.TileIndex;SquadronCompleteState.UnitCount;SquadronCompleteState.Units;TerritoryAirPatrolDto.ForeignPatrollingUnitCount;TerritoryAirPatrolDto.OwnPatrollingUnitGuids;TerritoryAirPatrolDto.PatrollingUnitCount;TerritoryAirPatrolDto.TerritoryIndex;TradePartnerStateDto.BuyAllStrategicsUpkeep;TradePartnerStateDto.BuyAllStrategicsUpkeepExact"),
        new("20261223_022459", "SR26", true, 6, 1, 357, 183, "6ED44377B97B39464F00D87A20B1887A84DE6C0A47C7F4B7D568F248755D3E63", "turns/turn_0357/empire_1/human_view.json.gz", 1, "EmbassyConflictDto.LastRefuserEmpireIndex"),
        new("20261223_022459", "SR26", true, 2, 1, 356, 35, "8DC18B418B15127DCFF88C3686DE658E645AEC927CC4F75F81DBE7D869F4D783", "turns/turn_0356/empire_1/human_view.json.gz", 44, "EmbassyConflictDto.OwnerIsLiege;NationalProjectBonusDto.BonusMoneyNetExact;NationalProjectBonusDto.BonusScienceNetExact;NationalProjectBonusDto.DefinitionName;NationalProjectBonusDto.NationalProjectFamily;NationalProjectBonusDto.ProjectGuid;NationalProjectBonusDto.SuccessfulIterations;NationalProjectBonusDto.SuccessfulIterationsExact;NationalProjectDto.CurrentTileIndex;NationalProjectDto.DistrictGuid;NationalProjectDto.EmpireIndex;NationalProjectDto.ExclusionRadius;NationalProjectDto.Family;NationalProjectDto.Guid;NationalProjectDto.IsOwnEmpire;NationalProjectDto.IsPlacedOnTerrain;NationalProjectDto.IterationCount;NationalProjectDto.LastCompletionTileIndex;NationalProjectDto.Level;NationalProjectDto.TileIndex;OwnUnitConditionDto.BombardCenterStrengthBonus;OwnUnitConditionDto.BombardSplashStrengthBonus;OwnUnitConditionDto.BombardStrengthBonus;SquadronCompleteState.IsInvisible;SquadronCompleteState.IsLockedByAirStrike;SquadronCompleteState.MovementRatio;SquadronCompleteState.MovementRatioExact;SquadronCompleteState.OwnAirfieldDistrictGuid;SquadronCompleteState.OwnAirfieldInactiveFlags;SquadronCompleteState.OwnAirfieldStatus;SquadronCompleteState.OwnAwakeState;SquadronCompleteState.OwnCarrierArmyGuid;SquadronCompleteState.OwnHealthRegen;SquadronCompleteState.OwnPatrolQueuedUnitGuids;SquadronCompleteState.OwnRosterVerified;SquadronCompleteState.OwnStealthDetection;SquadronCompleteState.OwnStealthMaxExact;SquadronCompleteState.OwnStealthRegenExact;SquadronCompleteState.OwnStealthRegenFailures;SquadronCompleteState.OwnStealthValueExact;SquadronCompleteState.OwnTurnsToReplenishStealth;SquadronCompleteState.OwnUncoveredCauseFlags;SquadronCompleteState.Upkeep;SquadronCompleteState.UpkeepExact;UnitCompleteState.CustomName;UnitCompleteState.Operations;UnitOperationsDto.BombardPerTurn;UnitOperationsDto.FlightState;UnitOperationsDto.HealthRegen;UnitOperationsDto.StrikeRadius"),
        new("20261223_022459", "SR26", false, 2, 0, 356, 38, "7D0BF6EE75503785D30030E68FF40D118110C4CB892ABB4FF2144D8895709B43", "action_views/T0356_E0_seq0002_post_settle.json", 1, "MajorDiplomaticRelationDto.SubmissionCostExact"),
        new("20261223_022459", "SR26", true, 10, 1, 358, 497, "4C05DA58F9A830692085803F4C7B1D6F57CE236B292EE1764D797FD3389F2653", "turns/turn_0358/empire_1/human_view.json.gz", 17, "NarrativeChoiceDto.ChoiceIndex;NarrativeChoiceDto.Description;NarrativeChoiceDto.Effects;NarrativeChoiceDto.FailureFlags;NarrativeChoiceDto.IsAvailable;NarrativeChoiceDto.Title;NarrativeEffectDto.Duration;NarrativeEffectDto.LocalizedAxis;NarrativeEventDto.Choices;NarrativeEventDto.DefinitionName;NarrativeEventDto.Description;NarrativeEventDto.EventGuid;NarrativeEventDto.LocalizationArgs;NarrativeEventDto.TargetColumn;NarrativeEventDto.TargetEntityGuid;NarrativeEventDto.TargetRow;NarrativeEventDto.Title;NarrativeEventDto.TriggerTurn"),
        new("20261223_022459", "SR26", false, 306, 1, 359, 927, "76C5850409E2D1CB3648A0858ADC75DE8A2C2E337D2590E2F6CF00DBC7E3C62E", "action_views/T0359_E1_seq0306_post_settle.json", 9, "NuclearStrikeDto.InstigatorEmpireIndex;NuclearStrikeDto.IsCanceled;NuclearStrikeDto.IsFirst;NuclearStrikeDto.IsFirstCapital;NuclearStrikeDto.OwnLauncherUnitGuid;NuclearStrikeDto.Radius;NuclearStrikeDto.TargetColumn;NuclearStrikeDto.TargetEmpireIndex;NuclearStrikeDto.TargetRow;NuclearStrikeDto.TargetTileIndex;NuclearStrikeDto.TurnLaunched;NuclearStrikeDto.TurnToTrigger"),
        new("20261223_022459", "SR26", false, 162, 1, 358, 602, "CAEAA8F491A5B544B6E5476010CED5A135735B9F762319B9103E14D567016919", "action_views/T0358_E1_seq0162_post_settle.json", 9, "OwnStrikeReport.Action;OwnStrikeReport.AsInitiator;OwnStrikeReport.OwnAirLosses;OwnStrikeReport.OwnFormation;OwnStrikeReport.OwnUnitIds;OwnStrikeReport.OwnWarSupportGain;OwnStrikeReport.OwnWarSupportGainExact;OwnStrikeReport.TileIndex;OwnStrikeReport.Viewer;OwnStrikeReport.WasInDogfight;PendingReportAck.TileIndex"),
        new("20261223_022459", "SR26", false, 156, 0, 358, 583, "6B37FDC58E5CBDB9F6F5D4C606ED86836791C5083035B01134A36D6BDBBC2712", "action_views/T0358_E0_seq0156_post_settle.json", 2, "PendingTreatyPropositionDto.Bribe;PendingTreatyPropositionDto.BribeExact"),
        new("20261223_022459", "SR26", true, 12, 3, 358, 497, "279D4150B6058DDDDF7EC48AE16260C199DE67EE9CA0E628BCCB1D65286AA034", "turns/turn_0358/empire_3/human_view.json.gz", 2, "ResearchQueueLink.Child;ResearchQueueLink.Parent"),
        new("20261223_022459", "SR26", true, 4, 3, 356, 35, "BCC58718492B6EEEBDD1BFC71B153196883979DF50DBB4F59399C0571456CB0D", "turns/turn_0356/empire_3/human_view.json.gz", 45, "SurrenderDemandTermDto.ClaimCreated;SurrenderDemandTermDto.CurrentStatus;SurrenderDemandTermDto.CurrentValidity;SurrenderDemandTermDto.DemandGainType;SurrenderDemandTermDto.DemandIndex;SurrenderDemandTermDto.GrievanceType;SurrenderDemandTermDto.Included;SurrenderDemandTermDto.MoneyPerGrievance;SurrenderDemandTermDto.MoneyPerGrievanceExact;SurrenderDemandTermDto.NumberOfGrievances;SurrenderDemandTermDto.TargetGainParamName;SurrenderDemandTermDto.WarCostPerGrievance;SurrenderDemandTermDto.WarCostPerGrievanceExact;SurrenderPropositionDto.DemandTerms;SurrenderPropositionDto.EditorSlot;SurrenderPropositionDto.EmpireToFill;SurrenderPropositionDto.IncludedDemandCost;SurrenderPropositionDto.IncludedDemandCostExact;SurrenderPropositionDto.IncludedTermsComplete;SurrenderPropositionDto.IncludedTerritoriesCost;SurrenderPropositionDto.IncludedTerritoriesCostExact;SurrenderPropositionDto.LoserEmpireIndex;SurrenderPropositionDto.MoneyRetributionCount;SurrenderPropositionDto.MoneyRetributionGainPer;SurrenderPropositionDto.MoneyRetributionGainPerExact;SurrenderPropositionDto.MoneyRetributionIncluded;SurrenderPropositionDto.MoneyRetributionWarCostPer;SurrenderPropositionDto.MoneyRetributionWarCostPerExact;SurrenderPropositionDto.MustIncludeDemands;SurrenderPropositionDto.OverallDemandCost;SurrenderPropositionDto.OverallDemandCostExact;SurrenderPropositionDto.ReceivesEdits;SurrenderPropositionDto.Status;SurrenderPropositionDto.SubmissionFailureFlags;SurrenderPropositionDto.SubmissionIncluded;SurrenderPropositionDto.SubmissionWarCost;SurrenderPropositionDto.SubmissionWarCostExact;SurrenderPropositionDto.TerritoryTerms;SurrenderPropositionDto.WinnerEmpireIndex;SurrenderPropositionDto.WinnerWarScore;SurrenderPropositionDto.WinnerWarScoreExact;SurrenderTerritoryTermDto.Connectivity;SurrenderTerritoryTermDto.FailureFlags;SurrenderTerritoryTermDto.TerritoryIndex;SurrenderTerritoryTermDto.WarCost;SurrenderTerritoryTermDto.WarCostExact"),
        new("20261223_022459", "SR26", false, 36, 0, 356, 89, "00490E12CB851DF3E10B698EFBB8A1100471947755ECD920CE3D4F463AF28194", "action_views/T0356_E0_seq0036_post_settle.json", 2, "SurrenderPropositionDto.IsForced;SurrenderPropositionDto.ProposedAtTurn"),
        new("20261222_192528", "SR24", true, 2, 1, 147, 54, "2249F9453C38DFBB46FFA1BD0334473F6ACF316C99C0D967D1CD97F9FFB8A191", "turns/turn_0147/empire_1/human_view.json.gz", 4, "CutForestProgressDto.GaugeSize;CutForestProgressDto.PollutionGain;CutForestProgressDto.ProductionGain;CutForestProgressDto.RemainingTurns;CutForestProgressDto.SiegePointNet;CutForestProgressDto.Stock;OwnArmyConditionDto.CutForest"),
        new("20261222_192528", "SR24", true, 1, 0, 147, 54, "E5A965D4197D8440C449558F2787351F470343579D111A479C9CE7D9C04F29A6", "turns/turn_0147/empire_0/human_view.json.gz", 6, "GiftPropositionDto.AvailableEntities;GiftPropositionDto.InfluenceCurrent;GiftPropositionDto.InfluenceExact;GiftPropositionDto.InitiatorEmpireIndex;GiftPropositionDto.IsInitiator;GiftPropositionDto.MoneyCurrent;GiftPropositionDto.MoneyExact;GiftPropositionDto.OtherEmpireIndex;GiftPropositionDto.ProposedAtTurn;GiftPropositionDto.Status"),
        new("20261222_192528", "SR24", false, 224, 0, 148, 623, "AA6C9665D1BB70C662160565C177EF1B4B33CC4A245FA7E9F4F22563F76E2583", "action_views/T0148_E0_seq0224_post_settle.json", 2, "SurrenderDemandTermDto.ConversionGain;SurrenderDemandTermDto.ConversionGainExact"),
        new("20261222_025604", "SR20r2", true, 2, 1, 296, 21, "790688A7B1BF8DF95640BB587D5EF9AD410185D3BF5026895D158E484AC8EFD6", "turns/turn_0296/empire_1/human_view.json.gz", 20, "CulturalOsmosisDto.AcceptFailureFlags;CulturalOsmosisDto.AcceptMoneyCost;CulturalOsmosisDto.AcceptMoneyCostExact;CulturalOsmosisDto.CivicChoiceName;CulturalOsmosisDto.CivicsPublicOrderPenalty;CulturalOsmosisDto.CivicsPublicOrderPenaltyExact;CulturalOsmosisDto.Details;CulturalOsmosisDto.DiscardFailureFlags;CulturalOsmosisDto.DiscardInfluenceCost;CulturalOsmosisDto.DiscardInfluenceCostExact;CulturalOsmosisDto.DiscardScienceBoost;CulturalOsmosisDto.DiscardScienceBoostExact;CulturalOsmosisDto.DiscardTriggeringGrievanceType;CulturalOsmosisDto.EffectsDefinition;CulturalOsmosisDto.InfluencerEmpireIndex;CulturalOsmosisDto.IsChoice;CulturalOsmosisDto.ItemName;CulturalOsmosisDto.OsmosisType;CulturalOsmosisDto.PlayerEventId;CulturalOsmosisDto.Receiver;CulturalOsmosisDto.SettlementGuid;CulturalOsmosisDto.SpyingOsmosis;CulturalOsmosisDto.TerritoryIndex"),
        new("20261222_025604", "SR20r2", true, 5, 0, 297, 446, "254C4C0413D7F94E483DEF96EB734DFF06400F1A1BDDB08DE9F9210AAEB6DC62", "turns/turn_0297/empire_0/human_view.json.gz", 6, "OccupiedCityObservationDto.CenterTileIndex;OccupiedCityObservationDto.ControllerEmpireIndex;OccupiedCityObservationDto.IsCaptured;OccupiedCityObservationDto.OriginalEmpireIndex;OccupiedCityObservationDto.SettlementGuid;OccupiedCityObservationDto.TerritoryIndex"),
        new("20261222_025604", "SR20r2", false, 112, 1, 296, 251, "8C8C17649250AC687CBE846565853309A6F98FE2F7A8CF33BA87D3A6896EE8A6", "action_views/T0296_E1_seq0112_post_settle.json", 3, "OwnStrikeReport.OwnCombatStrengthLostExact;OwnStrikeReport.OwnDistrictLosses;OwnStrikeReport.OwnHealthLostExact;OwnStrikeReport.OwnLandLosses;OwnStrikeReport.OwnLostCitiesCount;OwnStrikeReport.OwnLostTerritoriesCount;OwnStrikeReport.OwnLostTradeRoadsCount;OwnStrikeReport.OwnNavalLosses"),
        new("20261222_224459", "SR25", true, 8, 3, 148, 593, "6D67ABF94980CFF2834B64B44F2C0316418CD265F0AB81DA24682331070F05C0", "turns/turn_0148/empire_3/human_view.json.gz", 7, "ActiveTerritoryStealDto.DistrictGuid;ActiveTerritoryStealDto.StealerEmpireIndex;ActiveTerritoryStealDto.StealingArmyGuid;ActiveTerritoryStealDto.TerritoryIndex;ActiveTerritoryStealDto.TileIndex;ActiveTerritoryStealDto.TotalTurns;ActiveTerritoryStealDto.TurnAtStart"),
        new("20261222_224459", "SR25", false, 188, 0, 147, 536, "9573EB6BC8E8BA1B4FE0A1BE4BD50489247D0F69ACEF2A99B7E5602F7B7CCB66", "action_views/T0147_E0_seq0188_post_settle.json", 1, "AffinityChoice.TerritoryActionTurns"),
        new("20261222_224459", "SR25", true, 2, 1, 147, 48, "DB0F5EE9AC2620F2381E3B2B7C60374ADA1B1A18AC291B37C3A6A3BFBDD75879", "turns/turn_0147/empire_1/human_view.json.gz", 13, "BattleReinforcementDto.DirectJoinFailure;CampRequestDto.ArmyGuid;CampRequestDto.CanAccept;CampRequestDto.FailureFlags;CampRequestDto.MinorEmpireIndex;CampRequestDto.OfferedCampGuids;CampRequestDto.TileIndex;CampRequestDto.ViewerEmpireIndex;DiplomaticActionOptionDto.MoneyCost;DiplomaticActionOptionDto.MoneyCostExact;MajorDiplomaticRelationDto.GiftDraft;OwnGiftDraftDto.CancelOnly;OwnGiftDraftDto.Entities;OwnGiftDraftDto.Influence;OwnGiftDraftDto.Money;OwnGiftDraftDto.Recipient;OwnGiftDraftDto.Review;OwnGiftDraftDto.Sender"),
        new("20261222_224459", "SR25", true, 1, 0, 147, 48, "6C4183447BC2D7F3D4BCF094E89F88ED9297D1756BB81C2C80EEF3B3BE0EDF02", "turns/turn_0147/empire_0/human_view.json.gz", 13, "MinorActiveTreatyYieldsDto.AgentPatronageBonusExact;MinorActiveTreatyYieldsDto.IdeologicalAxisModifierNetExact;MinorActiveTreatyYieldsDto.InfluenceGainForMajorExact;MinorActiveTreatyYieldsDto.MoneyGainForMajorExact;MinorActiveTreatyYieldsDto.RentCostMultiplierExact;MinorActiveTreatyYieldsDto.ResearchGainForMajorExact;MinorActiveTreatyYieldsDto.TradeCostMultiplierExact;MinorActiveTreatyYieldsDto.TradingPatronageBonusExact;MinorFactionRelationDto.ActiveTreatyYields;MinorFactionRelationDto.InfluenceInvestmentTurnBegin;MinorPatronRankDto.EmpireIndex;MinorPatronRankDto.IsViewer;MinorPatronRankDto.PatronageShareExact;MinorPatronRankDto.PatronageStockExact;MinorPatronRankDto.Rank;VisibleStrikeSite.MinorEmpireIndex"),
        new("20261222_224459", "SR25", true, 3, 2, 147, 48, "10C27F300113B49023D93F3FE1C87AC3454C65F9557ECB8DC7E955B4DB1C2EBE", "turns/turn_0147/empire_2/human_view.json.gz", 1, "MinorFactionRelationDto.MoneyInvestmentTurnBegin"),
        new("20261222_224459", "SR25", false, 206, 1, 148, 611, "A3E2BB78D6680E817E2B0EFFF92ABFECB8A831AC276308E646873F07294C147C", "action_views/T0148_E1_seq0206_post_settle.json", 1, "NextFactionChoiceDto.NextFactionDisplayName"),
        new("20261221_040515", "SR15", false, 594, 3, 150, 2341, "E6B8337F2BF67FB8DCE555BC05C7D8870F70B3C5A1AB26CB4CAA47710A1A994B", "action_views/T0150_E3_seq0594_post_settle.json", 0, "ActiveRansackDto.ExtraHealthRatioExact"),
        new("20261221_040515", "SR15", false, 123, 0, 147, 382, "950E8AABDB81FD38C76872C0BBA7D75AF265321FFAB448ABFFE2FA14146F5226", "action_views/T0147_E0_seq0123_pre_action.json", 1, "BattleReinforcementDto.CanJoinAtDestination"),
        new("20261221_040515", "SR15", true, 5, 0, 148, 859, "00BA544E1C225BAAC91965305F8C04FDC5CF08308E5EE26CC9CFDCC1E3F39E8A", "turns/turn_0148/empire_0/human_view.json.gz", 7, "BattleViewerTurnDto.CanAbandonSiegeNow;BattleViewerTurnDto.CanContinueSiegeNow;SiegeSummaryDto.CanLaunchAssault;SiegeSummaryDto.CanLaunchSortie;SiegeSummaryDto.SiegeEnginesCount;SiegeSummaryDto.SiegeWorksStock;SiegeSummaryDto.WaitingForBesiegerFirstAction"),
        new("20261221_040515", "SR15", false, 220, 3, 148, 872, "196C88375FF96B7FB739E7104E94013A34A4E56F8DF64CEAFE1169CB970018BC", "action_views/T0148_E3_seq0220_pre_action.json", 1, "MercenaryInfoDto.BattleThirdPartyReinforcement"),
        new("20261221_195246", "SR19r2", true, 3, 2, 2, 40, "749CDFBCDC38757C1C3C44EDDC7086DDBDA4D319DD342FD98EEF2B42D5624874", "turns/turn_0002/empire_2/human_view.json.gz", 4, "ActiveRansackDto.FameRewardReceivedExact;ActiveRansackDto.FoodRewardReceivedExact;ActiveRansackDto.InfluenceRewardReceivedExact;ActiveRansackDto.MoneyRewardReceivedExact;ActiveRansackDto.PopulationRewardReceivedExact;ActiveRansackDto.ScienceRewardReceivedExact;ActiveRansackDto.TurnCompleted"),
        new("20261221_195246", "SR19r2", false, 106, 0, 4, 594, "20A5470C3C3DCB25192C2BC56368240D00026B0E02A2C79DBE27FD25C52250A9", "action_views/T0004_E0_seq0106_post_settle.json", 3, "AffinityChoice.ActiveTurnsRemaining;AffinityChoice.MinActiveLockTurns;SettlementUiInputsDto.AffinityModeRemainingActiveDuration"),
        new("20261221_064253", "SR16", true, 6, 1, 151, 403, "1DC77207A9A19D6514DF13E75FDEDA885FE94C272602D7DB3C9500216E2A516B", "turns/turn_0151/empire_1/human_view.json.gz", 5, "InvestmentQuoteDto.LifetimeGain;InvestmentQuoteDto.LifetimeGainExact;InvestmentQuoteDto.PatronageGain;InvestmentQuoteDto.PatronageGainExact;SiegeSummaryDto.SiegeWorksMax"),
        new("20261221_064253", "SR16", true, 5, 0, 151, 403, "8D11AF70254916543A130C5D40A9C5970E937652355D4AF09709175A20FBC528", "turns/turn_0151/empire_0/human_view.json.gz", 4, "SurrenderDemandTermDto.TargetTerritoryIndex;SurrenderPropositionDto.IncludedTerritoryIndices;SurrenderTerritoryTermDto.Included;SurrenderTerritoryTermDto.TargetedByDemandCount"),
        new("20261222_140825", "SR23", true, 10, 1, 255, 1160, "D18908A68E57CB7AC65CC60F641C8BCABBDBE5461983173B4B2A629FC4156B40", "turns/turn_0255/empire_1/human_view.json.gz", 20, "ArmyCompleteState.MercenaryDurationInTurns;BattleExternalSupportDto.AttackRange;BattleExternalSupportDto.CombatStrength;BattleExternalSupportDto.CombatStrengthExact;BattleExternalSupportDto.EmpireIndex;BattleExternalSupportDto.EntityGuid;BattleExternalSupportDto.EntityName;BattleExternalSupportDto.HealthRatio;BattleExternalSupportDto.IsSquadron;BattleExternalSupportDto.IsVisibleToViewer;BattleExternalSupportDto.LockedByBattle;BattleExternalSupportDto.SupportType;BattleExternalSupportDto.TileIndex;BattleExternalSupportDto.UnitCount;MercenaryInfoDto.ArmyGuid;MercenaryInfoDto.LenderEmpireIndex;MercenaryInfoDto.NumberOfTurnRemaining;MercenaryInfoDto.OriginalLenderEmpireIndex;MercenaryInfoDto.RenterEmpireIndex;MercenaryInfoDto.TurnWhenRentingStarted;MinorActiveTreatyYieldsDto.RentArmyPatronageBonusExact"),
        new("20261222_140825", "SR23", true, 4, 3, 253, 64, "17C96DC383BEC9AD20289B201DB4BE420EEBBCC66EC28A045877DBB98A98C1E6", "turns/turn_0253/empire_3/human_view.json.gz", 16, "EmpireRevolutionDetailDto.RevolutionTimer;SettlementCompleteState.ActiveSiege;SiegeSummaryDto.BesiegersCombatStrength;SiegeSummaryDto.BesiegersCombatStrengthExact;SiegeSummaryDto.CurrentMilitiaCount;SiegeSummaryDto.DefendersCombatStrength;SiegeSummaryDto.DefendersCombatStrengthExact;SiegeSummaryDto.MilitiaFatigueMax;SiegeSummaryDto.MilitiaFatigueNet;SiegeSummaryDto.MilitiaFatigueStock;SiegeSummaryDto.MilitiaMaximumSize;SiegeSummaryDto.MilitiaUnitsCount;SiegeSummaryDto.SettlementFortification;SiegeSummaryDto.SettlementFortificationExact;SiegeSummaryDto.SiegeWorksNet;SiegeSummaryDto.ViewerBattleSlot"),
        new("20261222_140825", "SR23", true, 1, 0, 253, 64, "0B04562A1AA021A8D29F096E4C71AB63D5F3243E6F67CA6FFEE7199B9E621A1E", "turns/turn_0253/empire_0/human_view.json.gz", 23, "SiegeSummaryDto.BattleGuid;SiegeSummaryDto.BesiegerArmyGuid;SiegeSummaryDto.BesiegerEmpireIndex;SiegeSummaryDto.BesiegingArmyGuids;SiegeSummaryDto.Column;SiegeSummaryDto.DefenderEmpireIndex;SiegeSummaryDto.DefendingArmyGuids;SiegeSummaryDto.FortificationImprovementDefinitionName;SiegeSummaryDto.FortificationLocalizedName;SiegeSummaryDto.IsVisibleToViewer;SiegeSummaryDto.MainBesiegerEmpireIndex;SiegeSummaryDto.MilitiaDefinitionName;SiegeSummaryDto.MilitiaLocalizedName;SiegeSummaryDto.OriginalOwnerEmpireIndex;SiegeSummaryDto.Row;SiegeSummaryDto.SettlementGuid;SiegeSummaryDto.SettlementName;SiegeSummaryDto.SiegeDataSource;SiegeSummaryDto.SiegeDataStale;SiegeSummaryDto.SiegeEngineFailureFlags;SiegeSummaryDto.SiegeGuid;SiegeSummaryDto.SiegeState;SiegeSummaryDto.TileIndex;SiegeSummaryDto.ViewerRole"),
        new("20261222_140825", "SR23", true, 2, 1, 253, 64, "6DA5012F131ECFAF4E2D32625686B63ACC6DE3B3E57B37E69B45413FCB61856C", "turns/turn_0253/empire_1/human_view.json.gz", 1, "SquadronCompleteState.IsLockedByBattle")
    };

    public static string Run(string archiveRoot) => Run(archiveRoot, FindRepoRoot());

    public static string Run(string archiveRoot, string repoRoot)
    {
        if (string.IsNullOrWhiteSpace(archiveRoot)) throw new ArgumentException("archiveRoot is required.", nameof(archiveRoot));
        if (string.IsNullOrWhiteSpace(repoRoot)) throw new ArgumentException("repoRoot is required.", nameof(repoRoot));
        ValidateGoldenManifest();
        var host = LoadHostAssemblies(Path.GetFullPath(repoRoot));
        try { return JsonSerializer.Serialize(EvaluateArchive(Path.GetFullPath(archiveRoot), host), ReportJsonOptions); }
        finally { host.Context.Unload(); }
    }

    public static int RunCli(string repoRoot, string[] args)
    {
        const string usage = "Usage: PlayerDataAudit <repoRoot> --historical-regression <archiveRoot> [--out <report.json>] | --self-test";
        string? archiveRoot = null, outPath = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length) outPath = args[++i];
            else if (args[i] == "--self-test") return RunSelfTest(repoRoot);
            else if (archiveRoot == null && !args[i].StartsWith("--", StringComparison.Ordinal)) archiveRoot = args[i];
            else { Console.Error.WriteLine(usage); return 2; }
        }
        if (string.IsNullOrWhiteSpace(archiveRoot)) { Console.Error.WriteLine(usage); return 2; }
        string json = Run(archiveRoot, repoRoot);
        if (!string.IsNullOrWhiteSpace(outPath))
        {
            string fullOut = Path.GetFullPath(outPath);
            string? dir = Path.GetDirectoryName(fullOut);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(fullOut, json + "\n", new UTF8Encoding(false));
        }
        Console.WriteLine(json);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.GetProperty("Passed").GetBoolean() ? 0 : 1;
    }

    public static int RunSelfTest() => RunSelfTest(FindRepoRoot());

    public static int RunSelfTest(string repoRoot)
    {
        static void Require(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("HistoricalRegression36 self-test failed: " + label);
        }
        ValidateGoldenManifest();
        string fullRepo = Path.GetFullPath(repoRoot);
        string tmp = Path.Combine(Path.GetTempPath(), "pda_hist36_selftest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            // 1. Sealed manifest check rejects Running runs.
            string runDir = Path.Combine(tmp, "20261223_022459_sample");
            Directory.CreateDirectory(runDir);
            string manifestPath = Path.Combine(runDir, "match_manifest.json");
            File.WriteAllText(manifestPath, "{\"Status\":\"Running\",\"GameId\":\"g1\",\"LastLoadId\":\"l1\"}", new UTF8Encoding(false));
            bool rejectedRunning = false;
            try { _ = ReadSealedManifest(runDir); }
            catch (InvalidDataException) { rejectedRunning = true; }
            Require(rejectedRunning, "Running manifest rejected");

            // 2. Action-view path traversal check rejects escaping RelativePath.
            File.WriteAllText(manifestPath, "{\"Status\":\"Completed\",\"GameId\":\"g1\",\"LastLoadId\":\"l1\"}", new UTF8Encoding(false));
            string dummySha = new('A', 64);
            File.WriteAllText(Path.Combine(runDir, "action_view_index.jsonl"),
                "{\"Seq\":50,\"Sha256\":\"" + dummySha + "\",\"RelativePath\":\"../escape.json\"}\n", new UTF8Encoding(false));
            bool rejectedTraversal = false;
            try { _ = ReadFrameBytes(runDir, GoldenFrames[0] with { Sha256Upper = dummySha }); }
            catch (InvalidDataException) { rejectedTraversal = true; }
            Require(rejectedTraversal, "action_view path traversal rejected");

            // 3. Round-trip SHA-256 verification for gzipped opening JSON.
            byte[] validJson = Encoding.UTF8.GetBytes(
                "{\"Meta\":{\"EmpireIndex\":0,\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":10,\"SandboxFrame\":42,\"BridgeVersion\":\"0.6.20\",\"WorldWidth\":20,\"WorldHeight\":10,\"NumberOfMajorEmpires\":2,\"KnownFameStandings\":[{\"EmpireIndex\":0,\"IsSelf\":true}]},\"Map\":{\"HexTilesIncluded\":false,\"ExploredHexTiles\":[]},\"Military\":{\"OwnArmies\":[],\"OwnSquadrons\":[],\"ActiveBattles\":[]}}");
            string validSha = ComputeSha256Upper(validJson);
            string gzPath = Path.Combine(runDir, "turns", "turn_0010", "empire_0", "human_view.json.gz");
            Directory.CreateDirectory(Path.GetDirectoryName(gzPath)!);
            WriteGzip(gzPath, validJson);
            var gzSpec = new GoldenFrame("20261223_022459", "SR26", true, 1, 0, 10, 42, validSha,
                "turns/turn_0010/empire_0/human_view.json.gz", 2, "TurnMetaAndVictoryState.GameId;TurnMetaAndVictoryState.BridgeVersion");
            byte[] readGz = ReadFrameBytes(runDir, gzSpec);
            Require(ComputeSha256Upper(readGz) == validSha, "gzip frame SHA-256 round-trip");
            Require(ComputeSha256Upper(readGz) != ComputeSha256Upper(Encoding.UTF8.GetBytes("{}")), "corrupted SHA-256 mismatch detected");

            // 4. Real DTO deserialization + PlayerViewBoundary.Check positive and negative controls.
            var host = LoadHostAssemblies(fullRepo);
            try
            {
                var propMaps = new Dictionary<Type, Dictionary<string, PropertyInfo>>();
                var framePass = EvaluateSingleFrame(runDir, "g1", "l1", gzSpec, host, propMaps);
                Require(framePass.ShaOk && framePass.ScopeOk && framePass.Deserialized && framePass.BoundaryOk, "valid synthetic frame passes real boundary");
                Require(framePass.FieldsVerified == 2 && framePass.FailedFields.Count == 0, "valid synthetic fields verified 2/2");

                var missingSpec = gzSpec with { FieldsCsv = "TurnMetaAndVictoryState.GameId;TurnMetaAndVictoryState.EmpireEndGameStatus" };
                var frameMissing = EvaluateSingleFrame(runDir, "g1", "l1", missingSpec, host, propMaps);
                Require(frameMissing.FieldsVerified == 1 && frameMissing.FailedFields.Count == 1, "null field fails verification");

                byte[] leakyJson = Encoding.UTF8.GetBytes(
                    "{\"Meta\":{\"EmpireIndex\":0,\"GameId\":\"g1\",\"LoadId\":\"l1\",\"Turn\":10,\"SandboxFrame\":42,\"BridgeVersion\":\"0.6.20\",\"WorldWidth\":20,\"WorldHeight\":10,\"NumberOfMajorEmpires\":2,\"KnownFameStandings\":[{\"EmpireIndex\":1,\"IsSelf\":true}]},\"Map\":{\"HexTilesIncluded\":false,\"ExploredHexTiles\":[]},\"Military\":{\"OwnArmies\":[],\"OwnSquadrons\":[],\"ActiveBattles\":[]}}");
                WriteGzip(gzPath, leakyJson);
                var frameLeak = EvaluateSingleFrame(runDir, "g1", "l1", gzSpec with { Sha256Upper = ComputeSha256Upper(leakyJson) }, host, propMaps);
                Require(!frameLeak.BoundaryOk && !string.IsNullOrEmpty(frameLeak.BoundaryError), "cross-seat standing leak rejected by real boundary");

                // 5. Missing archive produces HistoricalReplayOnly=true, CountsAsSameVersionLiveCoverage=false, Passed=false.
                string emptyRoot = Path.Combine(tmp, "empty_archive");
                Directory.CreateDirectory(emptyRoot);
                var missingReport = EvaluateArchive(emptyRoot, host);
                Require(!missingReport.Passed && missingReport.HistoricalReplayOnly && !missingReport.CountsAsSameVersionLiveCoverage, "missing archive fails honestly");
                Require(missingReport.Schema == SchemaVersion && missingReport.FramesExpected == ExpectedFrameCount && missingReport.FieldsExpected == ExpectedFieldCount, "report schema constants intact");
            }
            finally { host.Context.Unload(); }
            Console.WriteLine("[PASS] HistoricalRegression36 self-test (36 golden frames, 8 runs, 370 unique fields, real boundary controls)");
            return 0;
        }
        finally { if (Directory.Exists(tmp)) Directory.Delete(tmp, recursive: true); }
    }

    private static void WriteGzip(string path, byte[] payload)
    {
        using var fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionMode.Compress);
        gz.Write(payload, 0, payload.Length);
    }

    private static void ValidateGoldenManifest()
    {
        if (GoldenFrames.Length != ExpectedFrameCount)
            throw new InvalidDataException($"Expected {ExpectedFrameCount} golden frames, found {GoldenFrames.Length}.");
        var runKeys = GoldenFrames.Select(f => f.RunKey).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var required = RequiredRunKeys.Order(StringComparer.Ordinal).ToArray();
        if (runKeys.Length != ExpectedRunCount || !runKeys.SequenceEqual(required))
            throw new InvalidDataException("Golden frame run keys do not match the 8 required sealed runs.");
        if (GoldenFrames.Select(f => f.Sha256Upper).Distinct(StringComparer.Ordinal).Count() != ExpectedFrameCount)
            throw new InvalidDataException("Duplicate SHA-256 found in golden frame table.");
        var allFields = new HashSet<string>(StringComparer.Ordinal);
        int totalFields = 0, totalNonTrivial = 0;
        foreach (var gf in GoldenFrames)
        {
            if (gf.Sha256Upper.Length != 64 || !gf.Sha256Upper.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')))
                throw new InvalidDataException($"Invalid SHA-256 hex for {gf.RunKey} seq={gf.Seq}.");
            bool okTurn = gf.RelativePath.StartsWith("turns/", StringComparison.Ordinal) && gf.RelativePath.EndsWith("/human_view.json.gz", StringComparison.Ordinal);
            bool okAct = gf.RelativePath.StartsWith("action_views/", StringComparison.Ordinal) && gf.RelativePath.EndsWith(".json", StringComparison.Ordinal);
            if (gf.IsTurnOpening ? !okTurn : !okAct)
                throw new InvalidDataException($"Unexpected relative path for {gf.RunKey} seq={gf.Seq}: {gf.RelativePath}");
            var fields = SplitFields(gf.FieldsCsv);
            totalFields += fields.Length;
            totalNonTrivial += gf.ExpectedNonTrivial;
            foreach (string f in fields)
                if (!f.Contains('.', StringComparison.Ordinal) || !allFields.Add(f))
                    throw new InvalidDataException($"Invalid or duplicate golden field token: {f}");
        }
        if (totalFields != ExpectedFieldCount || allFields.Count != ExpectedFieldCount)
            throw new InvalidDataException($"Expected {ExpectedFieldCount} unique golden fields, found total={totalFields} unique={allFields.Count}.");
        if (totalNonTrivial != ExpectedNonTrivialBaseline)
            throw new InvalidDataException($"Expected {ExpectedNonTrivialBaseline} baseline non-trivial fields, found {totalNonTrivial}.");
    }

    private static string[] SplitFields(string fieldsCsv) =>
        fieldsCsv.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static string ComputeSha256Upper(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            for (var dir = new DirectoryInfo(Path.GetFullPath(start)); dir != null; dir = dir.Parent)
            {
                string probe = Path.Combine(dir.FullName, "src", "HumankindArena.Orchestrator", "bin", "Release", "net8.0", "HumankindArena.Orchestrator.dll");
                if (File.Exists(probe)) return dir.FullName;
            }
        }
        throw new FileNotFoundException("Could not locate repoRoot with built src/HumankindArena.Orchestrator/bin/Release/net8.0/HumankindArena.Orchestrator.dll.");
    }

    private static LoadedHost LoadHostAssemblies(string repoRoot)
    {
        string binDir = Path.Combine(repoRoot, "src", "HumankindArena.Orchestrator", "bin", "Release", "net8.0");
        string contractsDll = Path.Combine(binDir, "HumankindArena.Contracts.dll");
        string orchDll = Path.Combine(binDir, "HumankindArena.Orchestrator.dll");
        if (!File.Exists(contractsDll) || !File.Exists(orchDll))
            throw new FileNotFoundException($"Missing Release assemblies under {binDir}. Build HumankindArena.Orchestrator (Release) first.");
        var alc = new HostAssemblyContext(binDir);
        try
        {
            Assembly contractsAsm = alc.LoadFromAssemblyPath(contractsDll);
            Assembly orchAsm = alc.LoadFromAssemblyPath(orchDll);
            Type viewType = contractsAsm.GetType("HumankindArena.Contracts.EmpireCompleteHumanView", throwOnError: true)!;
            Type boundaryType = orchAsm.GetType("HumankindArena.Orchestrator.PlayerViewBoundary", throwOnError: true)!;
            MethodInfo? checkMethod = boundaryType.GetMethod("Check", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (checkMethod == null || checkMethod.GetParameters().Length != 4 || !ReferenceEquals(checkMethod.GetParameters()[0].ParameterType, viewType))
                throw new InvalidOperationException("PlayerViewBoundary.Check signature or Contracts type identity mismatch.");
            string? releaseVer = contractsAsm.GetType("ArenaRelease")?.GetField("Current", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetRawConstantValue() as string;
            return new LoadedHost(alc, viewType, checkMethod, releaseVer);
        }
        catch { alc.Unload(); throw; }
    }

    private static (string Status, string GameId, string LoadId) ReadSealedManifest(string runDir)
    {
        string manifestPath = Path.Combine(runDir, "match_manifest.json");
        if (!File.Exists(manifestPath)) throw new FileNotFoundException($"Missing match_manifest.json in {Path.GetFileName(runDir)}.");
        using var doc = JsonDocument.Parse(File.ReadAllBytes(manifestPath));
        var root = doc.RootElement;
        string? status = root.TryGetProperty("Status", out var st) ? st.GetString() : null;
        if (string.IsNullOrWhiteSpace(status) || string.Equals(status, "Running", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Run {Path.GetFileName(runDir)} is not sealed (Status={status}).");
        string? gameId = root.TryGetProperty("GameId", out var g) ? g.GetString() : null;
        string? loadId = root.TryGetProperty("LastLoadId", out var l) ? l.GetString() : null;
        if (string.IsNullOrWhiteSpace(gameId) || string.IsNullOrWhiteSpace(loadId))
            throw new InvalidDataException($"Run {Path.GetFileName(runDir)} manifest missing GameId or LastLoadId.");
        return (status, gameId, loadId);
    }

    private static byte[] ReadFrameBytes(string runDir, GoldenFrame frame)
    {
        string fullRun = Path.GetFullPath(runDir);
        string resolved;
        if (frame.IsTurnOpening)
        {
            resolved = Path.GetFullPath(Path.Combine(fullRun, "turns", FormattableString.Invariant($"turn_{frame.Turn:D4}"), FormattableString.Invariant($"empire_{frame.Seat}"), "human_view.json.gz"));
            EnsureInsideRun(fullRun, resolved);
            if (!File.Exists(resolved)) throw new FileNotFoundException($"Missing opening snapshot: {frame.RelativePath}");
            using var fs = File.OpenRead(resolved);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var ms = new MemoryStream();
            gz.CopyTo(ms);
            return ms.ToArray();
        }
        string indexPath = Path.Combine(fullRun, "action_view_index.jsonl");
        if (!File.Exists(indexPath)) throw new FileNotFoundException($"Missing action_view_index.jsonl in {Path.GetFileName(fullRun)}.");
        string? relPath = null;
        foreach (string line in File.ReadLines(indexPath))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var rowDoc = JsonDocument.Parse(line);
            var row = rowDoc.RootElement;
            if (!row.TryGetProperty("Seq", out var seqEl) || !row.TryGetProperty("Sha256", out var shaEl) || !row.TryGetProperty("RelativePath", out var rpEl)) continue;
            if (seqEl.GetInt32() == frame.Seq && string.Equals(shaEl.GetString(), frame.Sha256Upper, StringComparison.OrdinalIgnoreCase))
            {
                relPath = rpEl.GetString();
                break;
            }
        }
        if (string.IsNullOrWhiteSpace(relPath))
            throw new InvalidDataException($"Frame seq={frame.Seq} not found in action_view_index.jsonl for {frame.RunKey}.");
        resolved = Path.GetFullPath(Path.Combine(fullRun, relPath));
        EnsureInsideRun(fullRun, resolved);
        string normalized = Path.GetRelativePath(fullRun, resolved).Replace(Path.DirectorySeparatorChar, '/');
        if (!string.Equals(normalized, frame.RelativePath, StringComparison.Ordinal))
            throw new InvalidDataException($"Frame seq={frame.Seq} path mismatch: expected {frame.RelativePath}, got {normalized}.");
        if (!File.Exists(resolved)) throw new FileNotFoundException($"Missing action view file: {frame.RelativePath}");
        return File.ReadAllBytes(resolved);
    }

    private static void EnsureInsideRun(string fullRunDir, string candidatePath)
    {
        string rel = Path.GetRelativePath(fullRunDir, candidatePath);
        if (Path.IsPathRooted(rel) || rel == ".." || rel.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || rel.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidDataException("Path traversal blocked while resolving archived frame.");
    }

    private static RegressionReport EvaluateArchive(string archiveRoot, LoadedHost host)
    {
        var errors = new List<string>();
        var frameResults = new List<FrameResult>(ExpectedFrameCount);
        var runSummaries = new List<RunSummary>(ExpectedRunCount);
        var propMaps = new Dictionary<Type, Dictionary<string, PropertyInfo>>();
        int runsChecked = 0;
        bool rootExists = Directory.Exists(archiveRoot);
        if (!rootExists) errors.Add("Archive root directory does not exist.");
        foreach (var group in GoldenFrames.GroupBy(f => f.RunKey))
        {
            string runKey = group.Key, rev = group.First().Revision;
            int runFieldsExpected = group.Sum(f => SplitFields(f.FieldsCsv).Length);
            if (!rootExists)
            {
                runSummaries.Add(new RunSummary(runKey, rev, null, null, group.Count(), 0, runFieldsExpected, 0, 0, new List<string>()));
                continue;
            }
            string[] matches = Directory.GetDirectories(archiveRoot, runKey + "_*");
            if (matches.Length != 1)
            {
                errors.Add($"Run {runKey}: expected 1 archive directory, found {matches.Length}.");
                runSummaries.Add(new RunSummary(runKey, rev, null, null, group.Count(), 0, runFieldsExpected, 0, 0, new List<string>()));
                continue;
            }
            string runDir = Path.GetFullPath(matches[0]);
            string? status; string gameId, loadId;
            try { (status, gameId, loadId) = ReadSealedManifest(runDir); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                errors.Add($"Run {runKey}: manifest error ({ex.GetType().Name}: {ex.Message}).");
                runSummaries.Add(new RunSummary(runKey, rev, null, Path.GetFileName(runDir), group.Count(), 0, runFieldsExpected, 0, 0, new List<string>()));
                continue;
            }
            runsChecked++;
            int runPassed = 0, runVerified = 0, runViolations = 0;
            var bridgeVersions = new HashSet<string>(StringComparer.Ordinal);
            foreach (var frame in group)
            {
                var res = EvaluateSingleFrame(runDir, gameId, loadId, frame, host, propMaps);
                frameResults.Add(res);
                if (!string.IsNullOrEmpty(res.BridgeVersion)) bridgeVersions.Add(res.BridgeVersion);
                runVerified += res.FieldsVerified;
                if (!res.BoundaryOk) runViolations++;
                if (res.ShaOk && res.ScopeOk && res.Deserialized && res.BoundaryOk && res.FieldsVerified == res.FieldsExpected) runPassed++;
                else errors.Add($"Frame {frame.RunKey}/{frame.RelativePath}: sha={res.ShaOk} scope={res.ScopeOk} deser={res.Deserialized} boundary={res.BoundaryOk} fields={res.FieldsVerified}/{res.FieldsExpected} err={res.BoundaryError}");
            }
            runSummaries.Add(new RunSummary(runKey, rev, status, Path.GetFileName(runDir), group.Count(), runPassed, runFieldsExpected, runVerified, runViolations, bridgeVersions.Order(StringComparer.Ordinal).ToList()));
        }
        int framesChecked = frameResults.Count;
        int framesPassed = frameResults.Count(r => r.ShaOk && r.ScopeOk && r.Deserialized && r.BoundaryOk && r.FieldsVerified == r.FieldsExpected);
        int shaOk = frameResults.Count(r => r.ShaOk), shaMismatch = frameResults.Count(r => !r.ShaOk);
        int deserFail = frameResults.Count(r => r.ShaOk && !r.Deserialized);
        int boundaryViolations = frameResults.Count(r => r.Deserialized && !r.BoundaryOk);
        int fieldsVerified = frameResults.Sum(r => r.FieldsVerified), nonTrivial = frameResults.Sum(r => r.NonTrivialObserved);
        int openingCount = frameResults.Count(r => r.IsTurnOpening), actionCount = frameResults.Count(r => !r.IsTurnOpening);
        bool passed = runsChecked == ExpectedRunCount && framesChecked == ExpectedFrameCount && framesPassed == ExpectedFrameCount &&
            shaMismatch == 0 && deserFail == 0 && boundaryViolations == 0 && fieldsVerified == ExpectedFieldCount && errors.Count == 0;
        return new RegressionReport(SchemaVersion, passed, true, false, host.CurrentReleaseVersion,
            ExpectedRunCount, runsChecked, ExpectedFrameCount, framesChecked, framesPassed, openingCount, actionCount,
            shaOk, shaMismatch, deserFail, boundaryViolations, ExpectedFieldCount, fieldsVerified, nonTrivial,
            archiveRoot, runSummaries, frameResults, errors);
    }

    private static FrameResult EvaluateSingleFrame(
        string runDir, string gameId, string loadId, GoldenFrame frame, LoadedHost host,
        Dictionary<Type, Dictionary<string, PropertyInfo>> propMaps)
    {
        string[] expectedFields = SplitFields(frame.FieldsCsv);
        byte[] bytes;
        try { bytes = ReadFrameBytes(runDir, frame); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return new FrameResult(frame.RunKey, frame.Revision, frame.IsTurnOpening, frame.Seq, frame.Seat, frame.Turn, frame.SandboxFrame, frame.RelativePath, frame.Sha256Upper, null, false, false, false, false, $"{ex.GetType().Name}: {ex.Message}", null, expectedFields.Length, 0, 0, expectedFields.ToList());
        }
        string observedSha = ComputeSha256Upper(bytes);
        if (!string.Equals(observedSha, frame.Sha256Upper, StringComparison.OrdinalIgnoreCase))
            return new FrameResult(frame.RunKey, frame.Revision, frame.IsTurnOpening, frame.Seq, frame.Seat, frame.Turn, frame.SandboxFrame, frame.RelativePath, frame.Sha256Upper, observedSha, false, false, false, false, "Sha256Mismatch", null, expectedFields.Length, 0, 0, expectedFields.ToList());
        object? viewObj;
        try
        {
            viewObj = JsonSerializer.Deserialize(bytes, host.ViewType);
            if (viewObj == null)
                return new FrameResult(frame.RunKey, frame.Revision, frame.IsTurnOpening, frame.Seq, frame.Seat, frame.Turn, frame.SandboxFrame, frame.RelativePath, frame.Sha256Upper, observedSha, true, false, false, false, "NullDeserializedView", null, expectedFields.Length, 0, 0, expectedFields.ToList());
        }
        catch (JsonException ex)
        {
            return new FrameResult(frame.RunKey, frame.Revision, frame.IsTurnOpening, frame.Seq, frame.Seat, frame.Turn, frame.SandboxFrame, frame.RelativePath, frame.Sha256Upper, observedSha, true, false, false, false, $"JsonException: {ex.Path}", null, expectedFields.Length, 0, 0, expectedFields.ToList());
        }
        string? bridgeVersion = null;
        bool scopeOk = false;
        object? metaObj = GetProps(viewObj.GetType(), propMaps).TryGetValue("Meta", out var metaProp) ? metaProp.GetValue(viewObj) : null;
        if (metaObj != null)
        {
            var metaProps = GetProps(metaObj.GetType(), propMaps);
            string? mGame = metaProps.TryGetValue("GameId", out var pGame) ? pGame.GetValue(metaObj) as string : null;
            string? mLoad = metaProps.TryGetValue("LoadId", out var pLoad) ? pLoad.GetValue(metaObj) as string : null;
            int? mFrame = metaProps.TryGetValue("SandboxFrame", out var pFrame) && pFrame.GetValue(metaObj) is int fv ? fv : null;
            int? mSeat = metaProps.TryGetValue("EmpireIndex", out var pSeat) && pSeat.GetValue(metaObj) is int sv ? sv : null;
            int? mTurn = metaProps.TryGetValue("Turn", out var pTurn) && pTurn.GetValue(metaObj) is int tv ? tv : null;
            bridgeVersion = metaProps.TryGetValue("BridgeVersion", out var pVer) ? pVer.GetValue(metaObj) as string : null;
            scopeOk = mGame == gameId && mLoad == loadId && mFrame == frame.SandboxFrame && mSeat == frame.Seat && mTurn == frame.Turn;
        }
        bool boundaryOk = true; string? boundaryErr = null;
        try { host.BoundaryCheck.Invoke(null, new object?[] { viewObj, frame.Seat, gameId, frame.Turn }); }
        catch (Exception ex) when (ex is TargetInvocationException or ArgumentException or InvalidOperationException)
        {
            boundaryOk = false; var root = ex is TargetInvocationException tie ? tie.GetBaseException() : ex;
            boundaryErr = $"{root.GetType().Name}: {SanitizeBoundaryMessage(root.Message)}";
        }
        var wanted = expectedFields.ToDictionary(f => f, _ => new FieldProof(), StringComparer.Ordinal);
        string dtoNs = host.ViewType.Namespace ?? "HumankindArena.Contracts";
        using (var doc = JsonDocument.Parse(bytes))
            WalkVerify(doc.RootElement, viewObj, dtoNs, propMaps, wanted);
        var failed = expectedFields.Where(f => !wanted[f].IsVerified).ToList();
        return new FrameResult(frame.RunKey, frame.Revision, frame.IsTurnOpening, frame.Seq, frame.Seat, frame.Turn, frame.SandboxFrame, frame.RelativePath, frame.Sha256Upper, observedSha, true, scopeOk, true, boundaryOk, boundaryErr, bridgeVersion, expectedFields.Length, expectedFields.Length - failed.Count, expectedFields.Count(f => wanted[f].NonTrivial), failed);
    }

    private static string SanitizeBoundaryMessage(string? message) =>
        string.IsNullOrWhiteSpace(message) ? "BoundaryRejected"
        : message.Contains("City control", StringComparison.OrdinalIgnoreCase) ? "CityControlVisibility"
        : message.Contains("Battle", StringComparison.OrdinalIgnoreCase) ? "BattleScope"
        : message.Contains("trade", StringComparison.OrdinalIgnoreCase) ? "TradeScope"
        : message.Contains("scope", StringComparison.OrdinalIgnoreCase) ? "SeatScope"
        : message.Contains("Standings", StringComparison.OrdinalIgnoreCase) ? "LeaderboardScope"
        : message.Contains("Osmosis", StringComparison.OrdinalIgnoreCase) ? "OsmosisScope"
        : message.Length <= 80 ? message : message[..80];

    private static Dictionary<string, PropertyInfo> GetProps(Type type, Dictionary<Type, Dictionary<string, PropertyInfo>> cache) =>
        cache.TryGetValue(type, out var props) ? props
            : cache[type] = type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0).ToDictionary(p => p.Name, StringComparer.Ordinal);

    private static void WalkVerify(
        JsonElement json, object? node, string dtoNamespace,
        Dictionary<Type, Dictionary<string, PropertyInfo>> propMaps, Dictionary<string, FieldProof> wanted)
    {
        if (node == null || json.ValueKind != JsonValueKind.Object) return;
        Type nodeType = node.GetType();
        var props = GetProps(nodeType, propMaps);
        foreach (var item in json.EnumerateObject())
        {
            JsonElement j = item.Value;
            if (j.ValueKind == JsonValueKind.Null || !props.TryGetValue(item.Name, out var prop)) continue;
            string token = nodeType.Name + "." + item.Name;
            bool isTarget = wanted.TryGetValue(token, out var proof);
            if (!isTarget && j.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object)) continue;
            object? val = prop.GetValue(node);
            if (isTarget && proof != null)
            {
                proof.Matched++;
                if (val != null)
                {
                    proof.NotNull++;
                    if (IsJsonNonTrivial(j)) proof.NonTrivial = true;
                    if (j.ValueKind is not (JsonValueKind.Array or JsonValueKind.Object))
                    {
                        proof.Scalars++;
                        if (ScalarEquals(j, val, prop.PropertyType)) proof.Same++;
                        if (j.ValueKind == JsonValueKind.Number && val is float xf)
                        {
                            proof.Floats++;
                            if (j.TryGetDecimal(out decimal xd) &&
                                decimal.TryParse(JsonSerializer.Serialize(xf), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal rt) && xd == rt)
                                proof.FloatRoundtrip++;
                        }
                    }
                    else if (j.ValueKind == JsonValueKind.Array && val is ICollection coll)
                    {
                        proof.Arrays++;
                        if (coll.Count == j.GetArrayLength()) proof.Sizes++;
                    }
                }
            }
            if (val == null) continue;
            if (j.ValueKind == JsonValueKind.Array && val is IList list)
            {
                int idx = 0;
                foreach (var part in j.EnumerateArray())
                {
                    if (idx < list.Count && part.ValueKind == JsonValueKind.Object && list[idx]?.GetType().Namespace == dtoNamespace)
                        WalkVerify(part, list[idx], dtoNamespace, propMaps, wanted);
                    idx++;
                }
            }
            else if (j.ValueKind == JsonValueKind.Object && val.GetType().Namespace == dtoNamespace)
                WalkVerify(j, val, dtoNamespace, propMaps, wanted);
        }
    }

    private static bool IsJsonNonTrivial(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true, JsonValueKind.Array => value.GetArrayLength() > 0,
        JsonValueKind.Number => value.TryGetDouble(out double d) && d != 0d && d != -1d,
        JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
        JsonValueKind.Object => value.EnumerateObject().Any(), _ => false
    };

    private static bool ScalarEquals(JsonElement j, object val, Type declaredType) =>
        j.ValueKind == JsonValueKind.Number
            ? val switch
            {
                float sf => j.TryGetSingle(out float jf) && jf.Equals(sf),
                double df => j.TryGetDouble(out double jd) && jd.Equals(df),
                decimal dm => j.TryGetDecimal(out decimal jdm) && jdm == dm,
                sbyte or byte or short or ushort or int or uint or long or ulong =>
                    j.TryGetDecimal(out decimal jd0) && Convert.ToDecimal(val, CultureInfo.InvariantCulture) == jd0,
                _ => JsonNode.DeepEquals(JsonNode.Parse(j.GetRawText()), JsonSerializer.SerializeToNode(val, declaredType))
            }
            : JsonNode.DeepEquals(JsonNode.Parse(j.GetRawText()), JsonSerializer.SerializeToNode(val, declaredType));
}
