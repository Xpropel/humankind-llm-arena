using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    internal static void RunDeepRound03BDiplomacyWarGraphTests(Action<string, Action> Run)
    {
        Run("DeepR3B-1: Round 3B DTOs default fail-closed to null/-1 and keep WarScoreGlobalMultiplier property omitted", () =>
        {
            var act = new DiplomaticActionOptionDto();
            Assert(act.MoneyCost == null && act.MoneyCostExact == null &&
                   act.MyBadgeDeltas == null && act.PartnerBadgeDeltas == null,
                "DiplomaticActionOptionDto new fields must default to null.");

            var conflict = new EmbassyConflictDto();
            Assert(conflict.KnownThirdPartyRelations == null,
                "EmbassyConflictDto.KnownThirdPartyRelations must default to null.");

            var access = new EmbassyAccessDto();
            Assert(access.OwnedTradeRoadsCount == null && access.CurrentAbilities == null,
                "EmbassyAccessDto new fields must default to null.");

            var rel = new MajorDiplomaticRelationDto();
            Assert(rel.CanLaunchNuclearStrike == null &&
                   rel.KnownPartnerCityTerritoryCount == null &&
                   rel.KnownPartnerOccupiedCityTerritoryCount == null &&
                   rel.KnownPartnerVassalCityTerritoryCount == null &&
                   rel.SubmissionCostExact == null,
                "MajorDiplomaticRelationDto new fields must default to null.");

            var ws = new WarScoreSideBreakdownDto();
            Assert(ws.WarScoreGlobalMultiplierExact == null &&
                   typeof(WarScoreSideBreakdownDto).GetProperty("WarScoreGlobalMultiplier") == null,
                "WarScoreSideBreakdownDto must default WarScoreGlobalMultiplierExact to null and keep legacy property omitted.");

            var tp = new ThirdPartyRelationDto();
            Assert(tp.ThirdPartyEmpireIndex == -1 && tp.DiplomaticState == string.Empty && tp.EffectiveState == string.Empty,
                "ThirdPartyRelationDto must default fail-closed.");

            var bd = new DiplomaticBadgeDeltaDto();
            Assert(bd.BadgeName == string.Empty && bd.Delta == 0 && bd.AfterLevel == null,
                "DiplomaticBadgeDeltaDto must default fail-closed.");
        });

        Run("DeepR3B-2: Diplomatic actions render exact MoneyCost (0 vs countered bribe vs counter fee), badge deltas, and DestinationAgreements", () =>
        {
            var v = FieldView(1);
            v.Meta.IsAlive = true;
            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Rival",
                OtherFactionName = "Faction_Test",
                OtherEraIndex = 4,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "Peace",
                IsAtWar = false,
                WarScoreStatus = "None",
                MyWarSupport = 80f,
                TheirWarSupport = 45f,
                TheirWarSupportKnown = true,
                Conflict = new EmbassyConflictDto
                {
                    ViewerEmpireIndex = 1,
                    PartnerEmpireIndex = 2,
                    RelationState = "Peace",
                    EffectiveState = "Peace",
                    CrisisStatus = "None",
                    DemandSourcesRead = true
                },
                PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Economical",
                    Status = "Countered",
                    InitiatorEmpireIndex = 1,
                    SignerEmpireIndex = 1,
                    TurnProposed = v.Meta.Turn,
                    Bribe = 375.5f,
                    BribeExact = 375.5m
                },
                AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new()
                    {
                        Action = "DeclareFormalWar",
                        IsAvailable = true,
                        CanAfford = true,
                        FailureFlags = "None",
                        DestinationState = "War",
                        DestinationAgreements = "Attack, DestroyTrade, NoBorder, Disinformation",
                        HasWarSupportPreview = true,
                        MoneyCost = 0f,
                        MoneyCostExact = 0m,
                        InfluenceCost = 0f,
                        InfluenceCostExact = 0m,
                        MyWarSupportGain = 0f,
                        MyWarSupportGainExact = 0m,
                        OtherWarSupportGain = 10f,
                        OtherWarSupportGainExact = 10m,
                        MyBadgeDeltas = new List<DiplomaticBadgeDeltaDto>
                        {
                            new() { BadgeName = "Hero", Delta = 1, AfterLevel = 2 },
                            new() { BadgeName = "Monster", Delta = 0, AfterLevel = 0 }
                        }
                    },
                    new()
                    {
                        Action = "SignAgreement",
                        IsAvailable = true,
                        CanAfford = true,
                        FailureFlags = "None",
                        DestinationState = "Peace",
                        DestinationAgreements = "NonAggression, AllResourceTrade, OpenBorder, ShareMaps",
                        HasWarSupportPreview = true,
                        MoneyCost = 375.5f,
                        MoneyCostExact = 375.5m,
                        InfluenceCost = 0f,
                        InfluenceCostExact = 0m,
                        MyWarSupportGain = 0f,
                        MyWarSupportGainExact = 0m,
                        OtherWarSupportGain = 0f,
                        OtherWarSupportGainExact = 0m
                    },
                    new()
                    {
                        Action = "CounterAgreement",
                        IsAvailable = true,
                        CanAfford = true,
                        FailureFlags = "None",
                        DestinationState = "Peace",
                        DestinationAgreements = "Unknown, Unknown, Unknown, Unknown",
                        HasWarSupportPreview = true,
                        MoneyCost = 220f,
                        MoneyCostExact = 220m,
                        InfluenceCost = 0f,
                        InfluenceCostExact = 0m,
                        MyWarSupportGain = 0f,
                        MyWarSupportGainExact = 0m,
                        OtherWarSupportGain = 0f,
                        OtherWarSupportGainExact = 0m,
                        PartnerBadgeDeltas = new List<DiplomaticBadgeDeltaDto>
                        {
                            new() { BadgeName = "Pacifist", Delta = 1, AfterLevel = 1 }
                        }
                    }
                }
            };
            v.Diplomacy.MajorRelations.Add(rel);

            string panel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(panel.Contains("`DeclareFormalWar`(Money=0,", StringComparison.Ordinal) &&
                   panel.Contains("NextState=`War`", StringComparison.Ordinal) &&
                   panel.Contains("NextAgreements=`Attack, DestroyTrade, NoBorder, Disinformation`", StringComparison.Ordinal) &&
                   panel.Contains("MyBadges=`+1 Hero->Lv2`", StringComparison.Ordinal) &&
                   !panel.Contains("Monster->Lv0", StringComparison.Ordinal),
                $"DeclareFormalWar exact zero cost / destination / badge rendering mismatch:\n{panel}");

            Assert(panel.Contains("`SignAgreement`(Money=375.5,", StringComparison.Ordinal) &&
                   panel.Contains("NextAgreements=`NonAggression, AllResourceTrade, OpenBorder, ShareMaps`", StringComparison.Ordinal),
                $"SignAgreement countered bribe / destination agreements mismatch:\n{panel}");

            Assert(!panel.Contains("Money=unknown", StringComparison.Ordinal),
                $"Priced/free native actions must not render Money=unknown:\n{panel}");

            // On a fresh incoming Proposed offer, SignAgreement is 0 Money and CounterAgreement shows exact counter fee (220).
            rel.PendingAgreementProposition = new DiplomaticPropositionDto
            {
                Category = "Economical",
                Status = "Proposed",
                InitiatorEmpireIndex = 2,
                SignerEmpireIndex = 1,
                TurnProposed = v.Meta.Turn,
                Bribe = 220f,
                BribeExact = 220m
            };
            rel.AvailableActions[1].MoneyCost = 0f;
            rel.AvailableActions[1].MoneyCostExact = 0m;
            string proposedPanel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(proposedPanel.Contains("`SignAgreement`(Money=0,", StringComparison.Ordinal) &&
                   proposedPanel.Contains("`CounterAgreement`(Money=220,", StringComparison.Ordinal) &&
                   proposedPanel.Contains("PartnerBadges=`+1 Pacifist->Lv1`", StringComparison.Ordinal) &&
                   !proposedPanel.Contains("NextAgreements=`Unknown, Unknown, Unknown, Unknown`", StringComparison.Ordinal) &&
                   !proposedPanel.Contains("Money=unknown", StringComparison.Ordinal),
                $"Proposed SignAgreement/CounterAgreement rendering mismatch:\n{proposedPanel}");

            // Truly unknown (null) MoneyCostExact must still render "unknown", never fabricated 0.
            var unknownOpt = new DiplomaticActionOptionDto { Action = "DeclareFormalWar" };
            Assert(EnginePanelInspector.DiplomaticMoney(unknownOpt) == "unknown",
                "Null MoneyCostExact/MoneyCost must remain unknown.");
        });

        Run("DeepR3B-3: KnownThirdPartyRelations enforces strict FoW gating and Pre-War Impact summarizes graph, trade roads, nuclear, consulate and surrender terms", () =>
        {
            var v = FieldView(1); // E1=self, E2=met; E0 & E3 unmet initially
            v.Meta.NumberOfMajorEmpires = 5;
            v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 0, IsSelf = false });
            v.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 3, IsSelf = false });
            // E4 remains UNMET!
            v.Diplomacy.ExpansionActive = true;

            var rel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherEmpireName = "Rival",
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true,
                WarScoreStatus = "Direct",
                CanLaunchNuclearStrike = true,
                KnownPartnerCityTerritoryCount = 6,
                KnownPartnerOccupiedCityTerritoryCount = 2,
                KnownPartnerVassalCityTerritoryCount = 3,
                SubmissionCostExact = 137.5m,
                ViewerAccess = new EmbassyAccessDto
                {
                    ViewerEmpireIndex = 1,
                    PartnerEmpireIndex = 2,
                    OwnedTradeRoadsCount = 4,
                    CurrentAbilities = "Attack|NuclearStrike"
                },
                ConsulateAgreements = new List<ConsulateAgreementDto>
                {
                    new() { AgreementType = "ShareEmbassies", State = "Accepted", InitiatorEmpireIndex = 1, TurnActivated = 120 },
                    new() { AgreementType = "Demilitarize", State = "Frozen", InitiatorEmpireIndex = 2, TurnActivated = 121 }
                },
                Conflict = new EmbassyConflictDto
                {
                    ViewerEmpireIndex = 1,
                    PartnerEmpireIndex = 2,
                    RelationState = "War",
                    EffectiveState = "War",
                    CrisisStatus = "None",
                    KnownPartnerVassals = new List<int> { 0 },
                    KnownThirdPartyRelations = new List<ThirdPartyRelationDto>
                    {
                        new() { ThirdPartyEmpireIndex = 3, DiplomaticState = "Alliance", EffectiveState = "Alliance" },
                        new() { ThirdPartyEmpireIndex = 0, DiplomaticState = "VassalToLiege", EffectiveState = "VassalToLiege" },
                        new() { ThirdPartyEmpireIndex = 4, DiplomaticState = "War", EffectiveState = "War" } // UNMET E4 must be masked!
                    }
                }
            };
            v.Diplomacy.MajorRelations.Add(rel);

            string line = EnginePanelInspector.FormatPreWarImpactLine(v, rel);
            Assert(line.Contains("- **Pre-War Impact**:", StringComparison.Ordinal) &&
                   line.Contains("Allies=[E3]", StringComparison.Ordinal) &&
                   line.Contains("Vassals=[E0]", StringComparison.Ordinal) &&
                   !line.Contains("E4", StringComparison.Ordinal) &&
                   line.Contains("TradeRoads=`4`", StringComparison.Ordinal) &&
                   line.Contains("Abilities=`Attack|NuclearStrike`", StringComparison.Ordinal) &&
                   line.Contains("ActiveConsulate=[ShareEmbassies]", StringComparison.Ordinal) &&
                   !line.Contains("Demilitarize", StringComparison.Ordinal) &&
                   line.Contains("CanLaunchNuclearStrike=`True`", StringComparison.Ordinal) &&
                   line.Contains("KnownCityTerrs=`6`", StringComparison.Ordinal) &&
                   line.Contains("KnownOccupiedCityTerrs=`2`", StringComparison.Ordinal) &&
                   line.Contains("KnownVassalCityTerrs=`3`", StringComparison.Ordinal) &&
                   line.Contains("SubmissionCost=`137.5`", StringComparison.Ordinal),
                $"Pre-War Impact line mismatch:\n{line}");

            // Full diplomacy panel must embed the Pre-War Impact line and never mention unmet E4.
            string panel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(panel.Contains("- **Pre-War Impact**:", StringComparison.Ordinal) &&
                   !panel.Contains("E4", StringComparison.Ordinal),
                $"Diplomacy panel must include FoW-safe Pre-War Impact line:\n{panel}");

            // Native 0 and false must render distinctly from null.
            rel.ViewerAccess.OwnedTradeRoadsCount = 0;
            rel.ViewerAccess.CurrentAbilities = null;
            rel.CanLaunchNuclearStrike = false;
            rel.KnownPartnerCityTerritoryCount = 0;
            rel.KnownPartnerOccupiedCityTerritoryCount = null;
            rel.KnownPartnerVassalCityTerritoryCount = 0;
            rel.SubmissionCostExact = null;
            rel.Conflict.KnownPartnerVassals = new List<int>();
            rel.Conflict.KnownThirdPartyRelations = new List<ThirdPartyRelationDto>();
            string zeroLine = EnginePanelInspector.FormatPreWarImpactLine(v, rel);
            Assert(zeroLine.Contains("Graph(none known)", StringComparison.Ordinal) &&
                   zeroLine.Contains("TradeRoads=`0`", StringComparison.Ordinal) &&
                   !zeroLine.Contains("Abilities=", StringComparison.Ordinal) &&
                   zeroLine.Contains("CanLaunchNuclearStrike=`False`", StringComparison.Ordinal) &&
                   zeroLine.Contains("KnownCityTerrs=`0`", StringComparison.Ordinal) &&
                   !zeroLine.Contains("KnownOccupiedCityTerrs=", StringComparison.Ordinal) &&
                   zeroLine.Contains("KnownVassalCityTerrs=`0`", StringComparison.Ordinal) &&
                   !zeroLine.Contains("SubmissionCost=", StringComparison.Ordinal),
                $"Native 0/false vs null Pre-War Impact mismatch:\n{zeroLine}");

            // PartialyKnown contact must NEVER emit third-party Graph(...).
            rel.IsFullyKnown = false;
            rel.DiplomaticState = "PartialyKnown";
            rel.Conflict.RelationState = "PartialyKnown";
            rel.Conflict.EffectiveState = "PartialyKnown";
            rel.Conflict.KnownThirdPartyRelations = new List<ThirdPartyRelationDto>
            {
                new() { ThirdPartyEmpireIndex = 3, DiplomaticState = "Alliance", EffectiveState = "Alliance" }
            };
            string partialLine = EnginePanelInspector.FormatPreWarImpactLine(v, rel);
            Assert(!partialLine.Contains("Graph(", StringComparison.Ordinal) &&
                   !partialLine.Contains("E3", StringComparison.Ordinal),
                $"PartialyKnown contact must hide third-party diplomatic graph:\n{partialLine}");
        });

        Run("DeepR3B-4: WarScoreGlobalMultiplierExact renders cleanly and TotalWarScore==0 explains zero buckets clearly", () =>
        {
            var v = FieldView(1);
            v.Meta.GameId = "g-ws3b";
            v.Meta.LoadId = "l-ws3b";
            v.Meta.Turn = 356;
            v.Meta.SandboxFrame = 900;
            var warRel = new MajorDiplomaticRelationDto
            {
                OtherEmpireIndex = 2,
                OtherIsAlive = true,
                IsFullyKnown = true,
                DiplomaticState = "War",
                IsAtWar = true,
                WarScoreStatus = "Direct",
                MyCurrentWarScoreExact = 0m,
                TheirCurrentWarScoreExact = 62.5m
            };
            v.Diplomacy.MajorRelations.Add(warRel);

            var req = new DiplomaticDetailRequest
            {
                Viewer = 1, Partner = 2, GameId = "g-ws3b", LoadId = "l-ws3b",
                Turn = 356, Kind = WarDiplomacyDetailChecks.WarScoreKind
            };
            var detail = new DiplomaticDetailResponse
            {
                Selection = req,
                SandboxFrame = 900,
                MyWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 1, OpponentEmpireIndex = 2,
                    TotalWarScoreExact = 0m,
                    WarScoreGlobalMultiplierExact = 1m
                },
                TheirWarScore = new WarScoreSideBreakdownDto
                {
                    EmpireIndex = 2, OpponentEmpireIndex = 1,
                    TotalWarScoreExact = 62.5m,
                    FromCapturedCitiesExact = 50m,
                    CapturedCityTerritoriesCount = 2,
                    WarScoreGlobalMultiplierExact = 1.25m
                }
            };

            Assert(WarDiplomacyDetailChecks.Safe(v, req, detail),
                "Valid WarScoreBreakdown response with WarScoreGlobalMultiplierExact must pass Safe.");

            string panel = WarDiplomacyDetailPanels.FormatWarScoreBreakdownPanel(v, warRel, detail);
            Assert(panel.Contains("- Total War Score: `0`", StringComparison.Ordinal) &&
                   panel.Contains("- War Score Global Multiplier: `x1`", StringComparison.Ordinal) &&
                   panel.Contains("- Breakdown components: all engine-reported buckets are `0` (Ongoing Demands=`0` [`0` demand(s)], Captured Enemy City Territories=`0` [`0` territory(ies)], Previous White Peace=`0`).", StringComparison.Ordinal) &&
                   !panel.Contains("none (> 0)", StringComparison.Ordinal) &&
                   panel.Contains("- War Score Global Multiplier: `x1.25`", StringComparison.Ordinal) &&
                   panel.Contains("Captured Enemy City Territories: `50` (`2` territory(ies))", StringComparison.Ordinal),
                $"WarScoreBreakdownPanel multiplier / zero-bucket note mismatch:\n{panel}");

            // Null TotalWarScoreExact and null multiplier still keep unknown / none (> 0) distinct from 0.
            var nullPanel = WarDiplomacyDetailPanels.FormatWarScoreBreakdownPanel(v, warRel, new DiplomaticDetailResponse
            {
                SandboxFrame = 900,
                MyWarScore = new WarScoreSideBreakdownDto { TotalWarScoreExact = null, WarScoreGlobalMultiplierExact = null },
                TheirWarScore = new WarScoreSideBreakdownDto { TotalWarScoreExact = 0m, WarScoreGlobalMultiplierExact = null }
            });
            Assert(nullPanel.Contains("- Total War Score: `unknown`", StringComparison.Ordinal) &&
                   nullPanel.Contains("- Breakdown components: none (> 0)", StringComparison.Ordinal) &&
                   !nullPanel.Contains("War Score Global Multiplier", StringComparison.Ordinal),
                $"Null war score / null multiplier formatting mismatch:\n{nullPanel}");
        });

        Run("DeepR3B-5: Source contracts verify IL-exact bindings, strict FoW gating, zero LocalEmpire reads, and <=980-line caps", () =>
        {
            string actionFacts = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyActionCostFacts.cs");
            string relFacts = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs");
            string l1Access = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");
            string extractor = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            string warDetails = V065Code("src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs");

            Assert(actionFacts.Contains("FillDiplomaticBadgesFor", StringComparison.Ordinal) &&
                   actionFacts.Contains("FillTreatyUpdateInfo", StringComparison.Ordinal) &&
                   actionFacts.Contains("FillUpgradedAgreements", StringComparison.Ordinal) &&
                   actionFacts.Contains("FillAgreementsBound", StringComparison.Ordinal) &&
                   actionFacts.Contains("ClampAgreements", StringComparison.Ordinal) &&
                   actionFacts.Contains("EmbassyBinding.SigningTransfer", StringComparison.Ordinal) &&
                   !actionFacts.Contains("GetCounterTreatyCost", StringComparison.Ordinal) &&
                   !actionFacts.Contains("GetCounterAgreementCost", StringComparison.Ordinal) &&
                   !actionFacts.Contains("ComputeIncomingMoneyDemandsSum", StringComparison.Ordinal) &&
                   !actionFacts.Contains("MoneyCostExact = 0", StringComparison.Ordinal) &&
                   !extractor.Contains("TryGetActionInfluenceCost", StringComparison.Ordinal) &&
                   relFacts.Contains("BribeCostPerTreatyType", StringComparison.Ordinal) &&
                   relFacts.Contains("BribeCostPerAgreementCategory", StringComparison.Ordinal) &&
                   actionFacts.Contains("ReputationVisibility.FullContact", StringComparison.Ordinal) &&
                   actionFacts.Contains("DiplomaticViewerRules.KnowsMajor", StringComparison.Ordinal),
                "DiplomacyActionCostFacts.cs must use verified L1 bindings and strict FoW gates.");

            Assert(relFacts.Contains("KnownThirdPartyRelations", StringComparison.Ordinal) &&
                   relFacts.Contains("OwnedTradeRoadsCount", StringComparison.Ordinal) &&
                   relFacts.Contains("CurrentAbilities", StringComparison.Ordinal) &&
                   relFacts.Contains("FullyKnown(emb)==true && ReputationVisibility.FullContact(data.EffectiveState)", StringComparison.Ordinal) &&
                   relFacts.Contains("DiplomaticViewerRules.KnowsMajor(meta,z)", StringComparison.Ordinal),
                "DiplomacyRelationFacts.cs must populate FoW-gated KnownThirdPartyRelations, OwnedTradeRoadsCount, and CurrentAbilities.");

            Assert(l1Access.Contains("CanLaunchNuclearStrikeAgainst", StringComparison.Ordinal) &&
                   l1Access.Contains("TryCanLaunchNuclearStrikeAgainst", StringComparison.Ordinal) &&
                   extractor.Contains("TryCanLaunchNuclearStrikeAgainst", StringComparison.Ordinal) &&
                   extractor.Contains("DiplomacyActionCostFacts.ResolveActionMoneyCost", StringComparison.Ordinal) &&
                   extractor.Contains("DiplomacyActionCostFacts.FillActionBadgeDeltas", StringComparison.Ordinal) &&
                   extractor.Contains("DiplomacyActionCostFacts.TryGetDestinationAgreements", StringComparison.Ordinal) &&
                   extractor.Contains("DiplomacyActionCostFacts.FillKnownPartnerTerritoryTerms", StringComparison.Ordinal) &&
                   extractor.Contains("DiplomacyActionCostFacts.ApplyPostDemandGiftAndSurrenderFacts", StringComparison.Ordinal),
                "DiplomacyAndMinorL1Access & DiplomacyAndMinorExtractor must wire all Round 3B L1 helpers.");

            Assert(warDetails.Contains("req.WarScoreGlobalMultiplier", StringComparison.Ordinal) &&
                   warDetails.Contains("WarScoreGlobalMultiplierExact", StringComparison.Ordinal),
                "WarDiplomacyDetails.cs must forward req.WarScoreGlobalMultiplier -> WarScoreGlobalMultiplierExact.");

            foreach (var (name, src) in new[]
            {
                ("DiplomacyActionCostFacts.cs", actionFacts),
                ("DiplomacyRelationFacts.cs", relFacts),
                ("DiplomacyAndMinorL1Access.cs", l1Access),
                ("DiplomacyAndMinorExtractor.cs", extractor),
                ("WarDiplomacyDetails.cs", warDetails)
            })
            {
                Assert(!src.Contains("LocalEmpire", StringComparison.Ordinal),
                    $"{name} must NEVER read or reference LocalEmpire.");
            }

            string[] ownedFiles =
            {
                "src/HumankindArena.Contracts/DiplomacyGraphAndActionModels.cs",
                "src/HumankindArena.Contracts/WarDiplomacyDetailModels.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyRelationFacts.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyActionCostFacts.cs",
                "src/HumankindLLMBridge/Orders/WarDiplomacyDetails.cs",
                "src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs",
                "src/HumankindArena.CliHost/Panels/WarDiplomacyDetailPanels.cs",
                "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs",
                "src/HumankindArena.Orchestrator/Tests/DeepRound03BDiplomacyWarGraphTests.cs"
            };
            foreach (string relPath in ownedFiles)
            {
                Assert(V065FileExists(relPath), $"Expected Round 3B file missing: {relPath}");
                int lines = V065LineCount(relPath);
                Assert(lines > 0 && lines <= 980, $"Round 3B file {relPath} exceeds 980-line cap ({lines} lines).");
            }
        });
    }
}
