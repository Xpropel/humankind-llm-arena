using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-18 Diplomacy &amp; Era verification suite (diplo-era-eng):
    /// - SR18-DiploEra-1 (B07): Cityless NoCity minor cleanly separates Current Actionability FIRST
    ///   from surviving native patronage stock, active treaties, and treaty yields (never labeling them
    ///   inactive/historical or combat-only when treaties survive); DemandResponses delegates to one predicate.
    /// - SR18-DiploEra-2 (B08): Cooldown timers name target, proposal type (unknown/unlinked), and
    ///   respondability=false across embassy access, inline summary, and exhaustion panel (incl. consulate/
    ///   gift/surrender pending offers and NumberOfTurnsBeforeCanProposeAgain fallback), plus unlinked
    ///   agreement/treaty hints and legacy unconfirmed proposal type.
    /// - SR18-DiploEra-3 (R04): RenounceGrievance rejects bad IDs, unknown actions, targetEntityGuid,
    ///   duplicate grievance/opportunity rows, wrong offender, target-flipped post-order snapshots, and
    ///   inconsistent prior states; confirms Applied with exact target identity on advancing Renounced frame.
    /// - SR18-DiploEra-4 (R14): Multi-party simultaneous surrender drafts render [Slot i/N], distinct-slot
    ///   banners, active-editor pointers, explicit multi-slot SurrenderSelection errors, and multi-row
    ///   FlagEcho diagnostics without recomputing engine war-score verdicts.
    /// - SR18-DiploEra-5 (Gift/Affinity/NextFaction/HighCap/A06): Gift editor verb gating + wire cap +
    ///   Countered/bundled assets; AffinityChoice Guide + lock hint + AffinityPalette blocked timers +
    ///   A06 levy cost unknown/0m/delta diagnostics; advance_era/culture_transition schema narrowing;
    ///   FormatDiplomacyEmbassyOptions highCapacity unclipping.
    /// - SR18-DiploEra-6 (Hygiene): Line caps (&lt;=1000L), 0 BOM, exact EOL preservation, 0 silent catches,
    ///   0 forbidden tokens, 0 .py references, and 0 credential prefixes across owned files.
    /// </summary>
    public static class SR18DiploEraEngTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR18-DiploEra-1 (B07): Cityless minor separates actionability first from surviving native stock, treaties, and yields", () =>
            {
                var surviving = new MinorFactionRelationDto
                {
                    MinorEmpireIndex = 7,
                    Name = "Rebels from the Brazilians",
                    IsPeaceful = false,
                    Status = "Young",
                    EraIndex = 5,
                    MyPatronageStock = 236f,
                    MyPatronageStockExact = 236m,
                    TotalPatronage = 300f,
                    TotalPatronageExact = 300m,
                    PatronageLevelApplied = 2,
                    PatronizeFailures = "NoCity",
                    CurrentPermission = "TradeResources, AllowInvestment",
                    EnactedTreatiesKnown = true,
                    EnactedTreatiesCount = 3,
                    EnactedTreaties = new List<string> { "OpenContact", "TradingCharter", "ProfitSharing" },
                    LiveTreatyQuotes = true,
                    TerritoryIndices = new List<int>(),
                    CampRequests = new List<CampRequestDto>(),
                    EnactTreatyFailures = new List<string> { "OpenContact=NoCity", "TradingCharter=NoCity", "Assimilate=NoCity" },
                    EnactTreatyCostsExact = new List<decimal?> { 129m, 259m, 1035m },
                    ActiveTreatyYields = new MinorActiveTreatyYieldsDto
                    {
                        MoneyGainForMajorExact = 8m,
                        TradingPatronageBonusExact = 2m
                    }
                };
                var peacefulNoCity = new MinorFactionRelationDto
                {
                    MinorEmpireIndex = 8,
                    Name = "Nomads",
                    IsPeaceful = true,
                    Status = "Young",
                    EraIndex = 2,
                    PatronizeFailures = "NoCity",
                    TerritoryIndices = new List<int>(),
                    CampRequests = new List<CampRequestDto>(),
                    EnactedTreaties = new List<string>(),
                    EnactedTreatiesCount = 0
                };
                var rebelNoCity = new MinorFactionRelationDto
                {
                    MinorEmpireIndex = 9,
                    Name = "Raiders",
                    IsPeaceful = false,
                    Status = "Young",
                    EraIndex = 2,
                    PatronizeFailures = "NoCity",
                    TerritoryIndices = new List<int>(),
                    CampRequests = new List<CampRequestDto>(),
                    EnactedTreaties = new List<string>(),
                    EnactedTreatiesCount = 0
                };
                var settled = new MinorFactionRelationDto
                {
                    MinorEmpireIndex = 10,
                    Name = "Settled",
                    IsPeaceful = true,
                    Status = "Zenith",
                    EraIndex = 3,
                    PatronizeFailures = "None",
                    TerritoryIndices = new List<int> { 14 },
                    CampRequests = new List<CampRequestDto>()
                };

                // Unified predicate (no DemandResponses divergence) and DeepR13D-1 preservation.
                foreach (var sample in new[] { surviving, peacefulNoCity, rebelNoCity, settled })
                {
                    Assert(DemandResponses.IsCitylessRebelMinor(sample) == EnginePanelInspector.IsCitylessRebelMinor(sample),
                        "DemandResponses.IsCitylessRebelMinor must match EnginePanelInspector for minorId=" + sample.MinorEmpireIndex);
                }
                Assert(!EnginePanelInspector.IsCitylessRebelMinor(surviving),
                    "DeepR13D-1 pin: surviving NoCity minor must not classify as cityless rebel.");
                Assert(EnginePanelInspector.IsNoCityLegacyBlockedMinor(surviving),
                    "Surviving NoCity minor must classify as IsNoCityLegacyBlockedMinor.");

                var view = BuildBaseView(turn: 297);
                view.Diplomacy.KnownMinorFactions.Add(surviving);
                string minorsPanel = EnginePanelInspector.FormatMinorsOnlyPanel(view);
                string dipHeader = EnginePanelInspector.FormatEmbeddedDiplomacyMinorHeaderLine(surviving);
                string dipCompact = EnginePanelInspector.FormatCompactEmbeddedMinorSummary(surviving);
                string hint = EnginePanelInspector.FormatMinorContactStepHint(surviving);
                string peaceHint = EnginePanelInspector.FormatMinorContactStepHint(peacefulNoCity);

                Assert(minorsPanel.Contains("Current Actionability: NONE — NoCity", StringComparison.Ordinal) &&
                       minorsPanel.IndexOf("Current Actionability: NONE — NoCity", StringComparison.Ordinal) <
                       minorsPanel.IndexOf("Surviving Native Stock & Treaties", StringComparison.Ordinal) &&
                       minorsPanel.Contains("ActiveTreaties=[OpenContact, TradingCharter, ProfitSharing]", StringComparison.Ordinal) &&
                       minorsPanel.Contains("SurvivingNativeTreatyYields=[Money=+8, TradePatronageBonus=+2]", StringComparison.Ordinal) &&
                       !minorsPanel.Contains("[Historical/Inactive", StringComparison.Ordinal) &&
                       !minorsPanel.Contains("legacy data (inactive)", StringComparison.Ordinal) &&
                       !minorsPanel.Contains("no diplomacy", StringComparison.Ordinal) &&
                       !minorsPanel.Contains("combat-only", StringComparison.Ordinal) &&
                       !minorsPanel.Contains("cost=", StringComparison.Ordinal),
                    "B07 minors panel separation failed:\n" + minorsPanel);
                Assert(dipHeader.Contains("Actionability=`NONE (NoCity — new patronage/treaty orders unavailable)`", StringComparison.Ordinal) &&
                       dipCompact.Contains("ActiveTreaties=[OpenContact, TradingCharter, ProfitSharing]", StringComparison.Ordinal) &&
                       !dipCompact.Contains("[Historical/Inactive", StringComparison.Ordinal) &&
                       !hint.Contains("hostile Rebels", StringComparison.Ordinal) &&
                       !peaceHint.Contains("hostile Rebels", StringComparison.Ordinal),
                    "B07 header/compact/hint wording failed.");

                string compactTag = EnginePanelInspector.FormatMinorPatronageCompactTag(surviving);
                Assert(compactTag.Contains("Actionability=`NONE(NoCity)`", StringComparison.Ordinal) &&
                       compactTag.Contains("ActiveTreaties=[OpenContact, TradingCharter, ProfitSharing]", StringComparison.Ordinal),
                    "B07 compact tag failed: " + compactTag);

                string prompt = TurnPromptAssembler.Assemble(
                    view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
                Assert(prompt.Contains("Actionability=`NONE (NoCity — new patronage/treaty orders blocked", StringComparison.Ordinal) &&
                       prompt.Contains("SurvivingNative: MyPatronageStock=`236`", StringComparison.Ordinal) &&
                       prompt.Contains("ActiveTreaties=[OpenContact, TradingCharter, ProfitSharing]", StringComparison.Ordinal),
                    "B07 prompt section failed:\n" + prompt);

                var preview = new NativeEmpireQueryResponse
                {
                    Selection = new NativeEmpireQueryRequest
                    {
                        Viewer = 0,
                        GameId = view.Meta.GameId,
                        LoadId = view.Meta.LoadId,
                        Turn = 297,
                        Kind = EmpirePreviewChecks.SphereMinorKind,
                        MinorEmpireIndex = 7
                    },
                    SandboxFrame = 9100,
                    Succeeded = true,
                    RequestStatus = "Completed",
                    SphereAndMinor = new SphereAndMinorPreviewDto
                    {
                        MinorEmpireIndex = 7,
                        PatronageNetLines = new List<NativeBreakdownLineDto>(),
                        KnownEmpirePatronageStocks = new List<EmpirePatronageStockDto>
                        {
                            new() { EmpireIndex = 0, PatronageStockExact = 236m }
                        }
                    }
                };
                string previewText = NativeEmpirePreviewPanels.Format(view, preview);
                Assert(previewText.Contains("Current Actionability: NONE — NoCity", StringComparison.Ordinal) &&
                       previewText.Contains("Stock=`236`", StringComparison.Ordinal),
                    "B07 NativeEmpirePreviewPanels failed:\n" + previewText);
            });

            run("SR18-DiploEra-2 (B08): Cooldown timers label target/type/respondability and never deny consulate/gift/surrender offers", () =>
            {
                var view = BuildBaseView(turn: 297);
                var rel = view.Diplomacy.MajorRelations[0];
                rel.ViewerAccess = new EmbassyAccessDto { ViewerEmpireIndex = 0, PartnerEmpireIndex = 1, ProposalTimeoutEndTurn = 299 };

                string noOffer = EnginePanelInspector.FormatEmbassyAccess(view, rel, compact: false);
                Assert(noOffer.Contains("Target=E1", StringComparison.Ordinal) &&
                       noOffer.Contains("TimerType=EmbassyProposalCooldown", StringComparison.Ordinal) &&
                       noOffer.Contains("ProposalType=unknown/unlinked", StringComparison.Ordinal) &&
                       noOffer.Contains("Respondable=false", StringComparison.Ordinal) &&
                       noOffer.Contains("not an incoming/pending offer awaiting reply", StringComparison.Ordinal),
                    "B08 no-offer embassy access mismatch: " + noOffer);

                // Pending consulate offer must switch to PendingOfferLink=unlinked.
                rel.PendingConsulateProposition = new ConsulatePropositionDto
                {
                    AgreementType = "Embassy",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 1,
                    SignerEmpireIndex = 0,
                    TurnProposed = 297
                };
                string withConsulate = EnginePanelInspector.FormatEmbassyAccess(view, rel, compact: true);
                Assert(withConsulate.Contains("PendingOfferLink=unlinked (separate from Pending Propositions listed below)", StringComparison.Ordinal) &&
                       !withConsulate.Contains("not an incoming/pending offer", StringComparison.Ordinal),
                    "B08 consulate pending offer mismatch: " + withConsulate);

                // Pending incoming gift must also switch to PendingOfferLink=unlinked.
                rel.PendingConsulateProposition = null;
                view.Diplomacy.PendingGifts.Add(new GiftPropositionDto
                {
                    Review = new string('A', 64),
                    InitiatorEmpireIndex = 1,
                    OtherEmpireIndex = 0,
                    IsInitiator = false,
                    Status = "Proposed",
                    ProposedAtTurn = 297,
                    MoneyCurrent = 50f,
                    MoneyExact = 50m,
                    InfluenceCurrent = 0f,
                    InfluenceExact = 0m,
                    AvailableEntities = new List<GiftEntityOptionDto>()
                });
                string withGift = EnginePanelInspector.FormatEmbassyAccess(view, rel, compact: true);
                Assert(withGift.Contains("PendingOfferLink=unlinked", StringComparison.Ordinal),
                    "B08 pending gift mismatch: " + withGift);

                // Submitted surrender offer must also switch to PendingOfferLink=unlinked.
                view.Diplomacy.PendingGifts.Clear();
                view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
                {
                    WinnerEmpireIndex = 1,
                    LoserEmpireIndex = 0,
                    EmpireToFill = 1,
                    Status = "Proposed",
                    IsForced = true,
                    ProposedAtTurn = 297,
                    OfferReference = new string('B', 64)
                });
                string withSurrender = EnginePanelInspector.FormatEmbassyAccess(view, rel, compact: true);
                Assert(withSurrender.Contains("PendingOfferLink=unlinked", StringComparison.Ordinal),
                    "B08 pending surrender mismatch: " + withSurrender);

                // NumberOfTurnsBeforeCanProposeAgain fallback without TimeoutEndTurn keeps full tags.
                view.LateWarTelemetry = new LateWarTelemetryDto
                {
                    ViewerEmpireIndex = 0,
                    Turn = 297,
                    SandboxFrame = 9100,
                    DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                    {
                        new() { OtherEmpireIndex = 1, TimeoutEndTurn = null, NumberOfTurnsBeforeCanProposeAgain = 2, WarScoreGlobalMultiplierExact = 1m }
                    }
                };
                string inlineCdOnly = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 1);
                var sbExh = new StringBuilder();
                LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbExh, view.LateWarTelemetry, 1);
                Assert(inlineCdOnly.Contains("target=E1; native timer does not name proposal type (unknown/unlinked); respondable=false", StringComparison.Ordinal) &&
                       sbExh.ToString().Contains("target=E1; native timer does not name proposal type (unknown/unlinked); respondable=false", StringComparison.Ordinal),
                    "B08 countdown-only fallback missing tags:\n" + inlineCdOnly + "\n" + sbExh);

                // Unlinked initiator/signer marks Respondability=unknown/unlinked.
                view.Diplomacy.SurrenderPropositions.Clear();
                rel.PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Information",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 2,
                    SignerEmpireIndex = 3,
                    TurnProposed = 297
                };
                string unlinkedPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
                Assert(unlinkedPanel.Contains("Respondability=unknown/unlinked", StringComparison.Ordinal),
                    "B08 panel missing unlinked respondability tag:\n" + unlinkedPanel);
            });

            run("SR18-DiploEra-3 (R04): RenounceGrievance rejects bad args/duplicates/target-flip and confirms exact identity", () =>
            {
                var view = BuildBaseView(turn: 200);
                var rel = view.Diplomacy.MajorRelations[0];
                rel.OtherEmpireIndex = 2;
                view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
                view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 3 });
                view.Diplomacy.GrievanceViewerEmpireIndex = 0;
                rel.GrievanceOpportunities.Add(new GrievanceOpportunityDto
                {
                    Action = "RenounceGrievance",
                    GrievanceIndex = 8,
                    TurnObserved = 195,
                    GrievanceType = "BorderFriction",
                    IsAvailable = true,
                    FailureFlags = "None",
                    NumberOfUsableGrievances = 1
                });
                view.Diplomacy.Grievances.Add(new GrievanceDto
                {
                    Index = 8,
                    AggrievedEmpireIndex = 0,
                    OffenderEmpireIndex = 2,
                    GrievanceType = "BorderFriction",
                    Status = "Active",
                    Renounced = false,
                    OverridedByDemand = false,
                    LinkedDemandIndex = 0 - 1,
                    TurnCreated = 195,
                    MaxDuration = 20,
                    TargetGainType = "Territory",
                    TargetTerritoryIndex = 12
                });

                string? CheckVal(string other, string gid, string act, Dictionary<string, string>? extra = null)
                {
                    var p = new Dictionary<string, string>
                    {
                        ["otherEmpireIndex"] = other,
                        ["grievanceIndex"] = gid,
                        ["action"] = act
                    };
                    if (extra != null)
                        foreach (var kv in extra) p[kv.Key] = kv.Value;
                    return SimulationOrderToolHandler.ValidateAgainstLiveState(
                        new GameActionCommandDto { ActionId = "v1", ActionType = "grievance_action", Parameters = p }, view);
                }

                Assert(CheckVal("0", "8", "RenounceGrievance")?.Contains("MissingEmpireId", StringComparison.Ordinal) == true &&
                       CheckVal("2", "8", "UnknownAct")?.Contains("InvalidGrievanceAction", StringComparison.Ordinal) == true &&
                       CheckVal("2", "8", "RenounceGrievance", new() { ["targetEntityGuid"] = "999" })?.Contains("GrievanceInvalidParameter", StringComparison.Ordinal) == true &&
                       CheckVal("3", "8", "RenounceGrievance")?.Contains("GrievanceWrongEmpire", StringComparison.Ordinal) == true,
                    "R04 validator must reject self-target, unknown action, targetEntityGuid, and wrong offender.");

                // Duplicate grievance opportunity row -> GrievanceActionAmbiguous.
                rel.GrievanceOpportunities.Add(new GrievanceOpportunityDto
                {
                    Action = "RenounceGrievance",
                    GrievanceIndex = 8,
                    TurnObserved = 195,
                    GrievanceType = "BorderFriction",
                    IsAvailable = true,
                    FailureFlags = "None",
                    NumberOfUsableGrievances = 1
                });
                Assert(CheckVal("2", "8", "RenounceGrievance")?.Contains("GrievanceActionAmbiguous", StringComparison.Ordinal) == true,
                    "R04 must reject duplicate GrievanceOpportunities rows.");
                rel.GrievanceOpportunities.RemoveAt(1);

                // Duplicate grievance index in list -> GrievanceAmbiguousId.
                view.Diplomacy.Grievances.Add(new GrievanceDto
                {
                    Index = 8,
                    AggrievedEmpireIndex = 0,
                    OffenderEmpireIndex = 2,
                    GrievanceType = "BorderFriction",
                    Status = "Active",
                    TurnCreated = 195
                });
                Assert(CheckVal("2", "8", "RenounceGrievance")?.Contains("GrievanceAmbiguousId", StringComparison.Ordinal) == true,
                    "R04 must reject duplicate grievanceId rows.");
                view.Diplomacy.Grievances.RemoveAt(1);

                // Diff verifier: target-flipped after snapshot & duplicate index on another offender stay Pending.
                var cmd = new GameActionCommandDto
                {
                    ActionId = "r04-ren-1",
                    ActionType = "grievance_action",
                    Parameters = new() { ["otherEmpireIndex"] = "2", ["grievanceIndex"] = "8", ["action"] = "RenounceGrievance" }
                };
                var ticket = new GameActionResultDto
                {
                    ActionId = "r04-ren-1",
                    ActionType = "grievance_action",
                    OrderType = "OrderExecuteGrievanceAction",
                    OrderResponse = "Valid",
                    PostOrderResponse = "Valid",
                    Succeeded = true
                };
                var flipped = CloneRenounceAfter(view, frame: 9101);
                flipped.Diplomacy.Grievances[0].OffenderEmpireIndex = 3;
                var resFlip = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, view, flipped);
                Assert(resFlip.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                       resFlip.Feedback.Contains("target/holder changed", StringComparison.Ordinal),
                    "R04 target flip must fail closed: " + resFlip.Feedback);

                var dupAfter = CloneRenounceAfter(view, frame: 9101);
                dupAfter.Diplomacy.Grievances.Add(new GrievanceDto { Index = 8, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 3, Status = "Active", TurnCreated = 195 });
                var resDup = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, view, dupAfter);
                Assert(resDup.Outcome == OrderOutcomeKind.PendingOrUnverified &&
                       resDup.Feedback.Contains("ambiguous duplicate", StringComparison.Ordinal),
                    "R04 duplicate post-order index must fail closed: " + resDup.Feedback);

                var okAfter = CloneRenounceAfter(view, frame: 9101);
                var resOk = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, view, okAfter);
                Assert(resOk.Outcome == OrderOutcomeKind.Applied &&
                       resOk.Feedback.Contains("Type=`BorderFriction`", StringComparison.Ordinal) &&
                       resOk.Feedback.Contains("Created=T195", StringComparison.Ordinal) &&
                       resOk.Feedback.Contains("Gain=`Territory`", StringComparison.Ordinal),
                    "R04 valid confirmation must carry exact identity tuple: " + resOk.Feedback);
            });

            run("SR18-DiploEra-4 (R14): Multi-party simultaneous surrender drafts label slots clearly without recomputing verdicts", () =>
            {
                var view = BuildBaseView(turn: 250);
                view.Meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = 2 });
                view.Diplomacy.MajorRelations.Add(new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 2,
                    OtherIsAlive = true,
                    IsFullyKnown = true,
                    IsAtWar = true,
                    DiplomaticState = "War"
                });
                view.Diplomacy.MajorRelations[0].IsAtWar = true;
                view.Diplomacy.MajorRelations[0].DiplomaticState = "War";

                view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
                {
                    WinnerEmpireIndex = 1,
                    LoserEmpireIndex = 0,
                    EmpireToFill = 0,
                    Status = "None",
                    EditorSlot = "CurrentSurrenderToOtherProposition",
                    ReceivesEdits = true,
                    IncludedTermsComplete = true,
                    WinnerWarScoreExact = 100m,
                    IncludedDemandCostExact = 0m,
                    IncludedTerritoriesCostExact = 0m,
                    OfferReference = new string('1', 64)
                });
                view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
                {
                    WinnerEmpireIndex = 0,
                    LoserEmpireIndex = 1,
                    EmpireToFill = 0,
                    Status = "None",
                    EditorSlot = "ForcedOtherToSurrenderProposition",
                    ReceivesEdits = false,
                    IncludedTermsComplete = true,
                    WinnerWarScoreExact = 80m,
                    IncludedDemandCostExact = 0m,
                    IncludedTerritoriesCostExact = 0m,
                    OfferReference = new string('2', 64)
                });
                view.Diplomacy.SurrenderPropositions.Add(new SurrenderPropositionDto
                {
                    WinnerEmpireIndex = 0,
                    LoserEmpireIndex = 2,
                    EmpireToFill = 0,
                    Status = "None",
                    EditorSlot = "ForcedOtherToSurrenderProposition",
                    ReceivesEdits = true,
                    IncludedTermsComplete = true,
                    WinnerWarScoreExact = 50m,
                    IncludedDemandCostExact = 0m,
                    IncludedTerritoriesCostExact = 0m,
                    OfferReference = new string('3', 64)
                });

                string dipPanel = EnginePanelInspector.InspectPanel(view, "diplomacy", null);
                Assert(dipPanel.Contains("3 separate slots — distinct bilateral wars/drafts; do not merge totals", StringComparison.Ordinal) &&
                       dipPanel.Contains("[Slot 1/3 vs E1, EditorSlot=CurrentSurrenderToOtherProposition, ReceivesEdits=True]", StringComparison.Ordinal) &&
                       dipPanel.Contains("[Slot 2/3 vs E1, EditorSlot=ForcedOtherToSurrenderProposition, ReceivesEdits=False]", StringComparison.Ordinal) &&
                       dipPanel.Contains("[Slot 3/3 vs E2, EditorSlot=ForcedOtherToSurrenderProposition, ReceivesEdits=True]", StringComparison.Ordinal) &&
                       dipPanel.Contains("Read only while another slot (`CurrentSurrenderToOtherProposition`) is active.", StringComparison.Ordinal),
                    "R14 SurrenderReadout multi-slot output mismatch:\n" + dipPanel);

                string prompt = TurnPromptAssembler.Assemble(
                    view, new ManualRepository(Path.Combine(FindRepoRoot(), "manuals"))).PromptMarkdown;
                Assert(prompt.Contains("Multiple Surrender Slots (`3` separate slots", StringComparison.Ordinal) &&
                       prompt.Contains("IncludedDemandCost=", StringComparison.Ordinal) &&
                       prompt.Contains("TerritoriesCost=", StringComparison.Ordinal),
                    "R14 prompt multi-slot output mismatch:\n" + prompt);

                var cancelSel = new SurrenderSelection { Other = 1, Op = "cancel" };
                Assert(cancelSel.Current(view) != null, "Unique active editable cancel slot must resolve.");
                var ambigCheck = new SurrenderSelection { Other = 1, Op = "accept" }.Check(view);
                Assert(ambigCheck != null && ambigCheck.Contains("Multiple (2) simultaneous surrender slots", StringComparison.Ordinal),
                    "R14 ambiguous selection must report multiple simultaneous slots: " + ambigCheck);

                string echo = SimulationOrderToolHandler.FormatSurrenderTermsFailureEcho(
                    new Dictionary<string, string> { ["otherEmpireIndex"] = "1", ["op"] = "accept" }, view);
                Assert(echo.Contains("2 simultaneous slots for E1", StringComparison.Ordinal),
                    "R14 FlagEcho must summarize simultaneous slots: " + echo);
            });

            run("SR18-DiploEra-5 (Gift/Affinity/Culture/HighCap/A06): Schema gating, wire cap, guide, and high-cap embassy unclipping", () =>
            {
                // 1) Gift gating: GiftCandidates without StartToFillGiftProposition or GiftDraft -> 0 gift verbs.
                var giftView = BuildBaseView(turn: 200);
                var giftRel = giftView.Diplomacy.MajorRelations[0];
                giftRel.GiftCandidates.Add(new GiftEntityOptionDto { EntityGuid = 101UL, GiftType = "Army", FailureFlags = "None" });
                giftRel.AvailableActions.Add(new DiplomaticActionOptionDto { Action = "ProposeAllianceTreaty", IsAvailable = true });

                var dipParams = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["empireId"] = new JsonObject { ["type"] = "integer" },
                        ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("ProposeAllianceTreaty"), ["description"] = "static" }
                    }
                };
                DynamicActionSchemaPersonalizer.Enrich("diplomacy", dipParams, giftView);
                var closedActions = (dipParams["properties"]!["action"]!["enum"] as JsonArray)!.Select(n => n!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
                Assert(!closedActions.Contains("OpenGift") && !closedActions.Contains("SetGiftAmount") && !closedActions.Contains("CancelGift"),
                    "GiftCandidates alone must not inject gift editor verbs.");

                // StartToFillGiftProposition available -> ONLY OpenGift.
                giftRel.AvailableActions.Add(new DiplomaticActionOptionDto { Action = "StartToFillGiftProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" });
                DynamicActionSchemaPersonalizer.Enrich("diplomacy", dipParams, giftView);
                var openActions = (dipParams["properties"]!["action"]!["enum"] as JsonArray)!.Select(n => n!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
                Assert(openActions.Contains("OpenGift") && !openActions.Contains("SetGiftAmount") && !openActions.Contains("CancelGift") &&
                       dipParams["properties"]!["action"]!["description"]!.GetValue<string>().Contains("16777.216", StringComparison.Ordinal),
                    "CanStart must expose only OpenGift and mention 16777.216 wire cap.");

                // Countered incoming gift with bundled asset in prompt lines.
                giftView.Diplomacy.PendingGifts.Add(new GiftPropositionDto
                {
                    Review = new string('C', 64),
                    InitiatorEmpireIndex = 1,
                    OtherEmpireIndex = 0,
                    IsInitiator = false,
                    Status = "Countered",
                    ProposedAtTurn = 200,
                    MoneyCurrent = 10f,
                    MoneyExact = 10m,
                    InfluenceCurrent = 5f,
                    InfluenceExact = 5m,
                    AvailableEntities = new List<GiftEntityOptionDto> { new() { EntityGuid = 777UL, GiftType = "Army", IsIncluded = true } }
                });
                var giftLines = V065FollowupRenderFacts.BuildPendingGiftPromptLines(giftView.Diplomacy, giftView);
                Assert(giftLines.Count == 1 && giftLines[0].Contains("IncludedAssets=[777]", StringComparison.Ordinal),
                    "BuildPendingGiftPromptLines must include bundled EntityGuids.");

                // 2) AffinityChoicePanel A06 + lock hint + AffinityPalette blocked summary.
                var affView = BuildBaseView(turn: 93);
                affView.Settlements.Add(new SettlementCompleteState { SettlementGuid = 500UL, Status = "City", Population = 5f, LiveMeasures = new SettlementLiveMeasuresDto { ExactYields = new CityYieldsExactDto { Population = 5m } } });
                affView.EraAndCulture.AffinityOrientation = "Militarist";
                affView.EraAndCulture.AffinityTargets = new AffinityChoiceSet
                {
                    ViewerEmpireIndex = 0,
                    Turn = 93,
                    SandboxFrame = 9100,
                    Ability = AffinityChoices.Militarist,
                    Targets = new List<AffinityChoice>
                    {
                        new() { TargetId = 500UL, FailureFlags = "None", CooldownTurns = 3, PopulationCost = null }
                    }
                };
                string descNull = AffinityChoicePanel.Describe(affView, affView.EraAndCulture.AffinityTargets.Targets[0]);
                Assert(descNull.Contains("one-shot levy Population cost unknown", StringComparison.Ordinal),
                    "A06-1c null cost must state unknown: " + descNull);
                var affSchema = TurnToolCatalog.AffinityDefinition(TurnToolCatalog.AllSpecs["use_affinity"], affView);
                Assert(System.Text.Json.JsonSerializer.Serialize(affSchema).Contains("cooldown=500(3t)", StringComparison.Ordinal),
                    "AffinityPalette must surface cooldown timer when no targets are ready.");

                // 3) NextFactionChoice culture_transition target enum narrowing + advance_era defer guidance.
                var cultView = BuildBaseView(turn: 100);
                cultView.EraAndCulture.HasChosenNextFaction = true;
                cultView.EraAndCulture.NextFactionName = "Faction_Era2_Carthage";
                cultView.EraAndCulture.IsNextFactionConfirmed = false;
                cultView.EraAndCulture.NextFactionChoice = new NextFactionChoiceDto
                {
                    IsChosen = true,
                    IsConfirmed = false,
                    NextFactionName = "Faction_Era2_Carthage",
                    CanConfirm = null,
                    CanCancel = null
                };
                var ctParams = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["op"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("confirm", "cancel"), ["description"] = "Op." },
                        ["target"] = new JsonObject { ["type"] = "string", ["description"] = "Target." }
                    }
                };
                DynamicActionSchemaPersonalizer.Enrich("culture_transition", ctParams, cultView);
                Assert((ctParams["properties"]!["target"]!["enum"] as JsonArray)!.Single()!.GetValue<string>() == "Faction_Era2_Carthage" &&
                       ctParams["properties"]!["op"]!["description"]!.GetValue<string>().Contains("unknown/locked", StringComparison.Ordinal),
                    "EnrichCultureTransition must narrow target enum and report unknown button state.");

                var advParams = new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject { ["defer"] = new JsonObject { ["type"] = "boolean", ["description"] = "defer" } }
                };
                DynamicActionSchemaPersonalizer.Enrich("advance_era", advParams, cultView);
                Assert(advParams["properties"]!["defer"]!["description"]!.GetValue<string>().Contains("NextFactionChoiceDto", StringComparison.Ordinal),
                    "EnrichAdvanceEra must explain defer=true.");

                // 4) FormatDiplomacyEmbassyOptions highCapacity unclipping (#668).
                var hcView = BuildBaseView(turn: 250);
                hcView.Diplomacy.ExpansionActive = true;
                hcView.Diplomacy.HasConsulate = true;
                var hcRel = hcView.Diplomacy.MajorRelations[0];
                hcRel.MyLeverageStockExact = 100m;
                for (int i = 0; i < 6; i++)
                {
                    hcRel.LeverageActions.Add(new LeverageActionDto { Name = "Leverage" + i, IsAvailable = true, FailureFlags = "None", LeveragePointCostExact = 10m + i });
                    hcRel.BribeCosts.Add(new BribeCostDto { CostKind = "AgreementCategory", Name = "Bribe" + i, CostExact = 20m + i });
                    hcRel.GrievanceOpportunities.Add(new GrievanceOpportunityDto { Action = "CreateDemand", GrievanceIndex = 10 + i, TurnObserved = 249, GrievanceType = "Border" + i, IsAvailable = true, FailureFlags = "None", NumberOfUsableGrievances = 6 });
                    hcView.Diplomacy.Grievances.Add(new GrievanceDto { Index = 10 + i, AggrievedEmpireIndex = 0, OffenderEmpireIndex = 1, TurnCreated = 249, GrievanceType = "Border" + i, Status = "Active", Renounced = false, OverridedByDemand = false, LinkedDemandIndex = 0 - 1 });
                }
                string compactEmb = V065FollowupRenderFacts.FormatDiplomacyEmbassyOptionsForCapacity(hcRel, verbose: false, hcView, highCapacity: false);
                string highCapEmb = V065FollowupRenderFacts.FormatDiplomacyEmbassyOptionsForCapacity(hcRel, verbose: false, hcView, highCapacity: true);
                Assert(compactEmb.Length <= 300 &&
                       highCapEmb.Length > 300 &&
                       highCapEmb.Contains("Leverage5", StringComparison.Ordinal) &&
                       highCapEmb.Contains("Bribe5", StringComparison.Ordinal) &&
                       highCapEmb.Contains("Border5", StringComparison.Ordinal),
                    $"HighCapacity embassy options must unclip all rows:\ncompact={compactEmb}\nhighCap={highCapEmb}");
            });

            run("SR18-DiploEra-6: Hygiene gate on SR-18 diplo-era-eng owned files", () =>
            {
                string root = FindRepoRoot();
                string[] lfFiles =
                {
                    "src/HumankindArena.CliHost/Panels/DiplomacyPanel.Compact.cs",
                    "src/HumankindArena.CliHost/Panels/DemandResponses.cs",
                    "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.Minor.cs",
                    "src/HumankindArena.CliHost/Panels/NativeEmpirePreviewPanels.cs",
                    "src/HumankindArena.CliHost/Panels/LateTelemetryInlineSummaries.cs",
                    "src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs",
                    "src/HumankindArena.CliHost/Panels/SurrenderReadout.cs",
                    "src/HumankindArena.CliHost/Panels/SurrenderBalance.cs",
                    "src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs",
                    "src/HumankindArena.CliHost/Panels/AffinityChoicePanel.cs",
                    "src/HumankindArena.CliHost/Prompts/TacticalReplyPrompt.cs",
                    "src/HumankindArena.CliHost/GrievanceActionEligibility.cs",
                    "src/HumankindArena.Orchestrator/Tools/Simulation/Validators/MilitaryAndSocietyValidator.cs",
                    "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/DemandActionDiffVerifier.cs",
                    "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/AffinityEvidence.cs",
                    "src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SocietyAndDiplomacyDiffVerifier.Affinity.cs",
                    "src/HumankindArena.Orchestrator/Tools/Simulation/Diagnostics/ActionFailureDiagnostics.FlagEcho.cs",
                    "src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs",
                    "src/HumankindArena.Orchestrator/Tools/Catalog/AffinityPalette.cs",
                    "src/PlayerScope/PlayerRules/SurrenderSelection.cs",
                    "src/HumankindArena.Orchestrator/Tests/SR18DiploEraEngTests.cs"
                };
                string[] crlfFiles =
                {
                    "src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs",
                    "src/HumankindArena.CliHost/Prompts/Sections/MilitaryAndDiplomacyPromptSection.cs",
                    "src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs",
                    "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs"
                };
                string[] forbidden = { "?? " + "0", ".GetValueOrDefault" + "()", "sk-" + "st-" };
                var silentCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);

                foreach (string rel in lfFiles.Concat(crlfFiles))
                {
                    string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                    Assert(File.Exists(full), "Missing file: " + rel);
                    byte[] raw = File.ReadAllBytes(full);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " must not carry UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
                    Assert(lines <= 1000, rel + " exceeds 1000 lines: " + lines);
                    foreach (string tok in forbidden)
                        Assert(!text.Contains(tok, StringComparison.Ordinal), rel + " contains forbidden token.");
                    Assert(!silentCatch.IsMatch(text), rel + " contains silent empty catch.");
                    if (crlfFiles.Contains(rel, StringComparer.Ordinal))
                        Assert(raw.Count(b => b == 0x0D) == raw.Count(b => b == 0x0A), rel + " must preserve pure CRLF.");
                    else
                        Assert(Array.IndexOf(raw, (byte)0x0D) < 0, rel + " must use pure LF.");
                }
            });
        }

        private static EmpireCompleteHumanView CloneRenounceAfter(EmpireCompleteHumanView before, int frame)
        {
            var g = before.Diplomacy.Grievances[0];
            return new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    BridgeVersion = before.Meta.BridgeVersion,
                    GameId = before.Meta.GameId,
                    LoadId = before.Meta.LoadId,
                    EmpireIndex = before.Meta.EmpireIndex,
                    Turn = before.Meta.Turn,
                    SandboxFrame = frame,
                    NumberOfMajorEmpires = before.Meta.NumberOfMajorEmpires,
                    IsAlive = true,
                    KnownFameStandings = before.Meta.KnownFameStandings.Select(f => new FameStandingDto { EmpireIndex = f.EmpireIndex }).ToList()
                },
                Diplomacy = new DiplomacyCompleteState
                {
                    GrievanceViewerEmpireIndex = 0,
                    MajorRelations = new List<MajorDiplomaticRelationDto>
                    {
                        new() { OtherEmpireIndex = 2, OtherIsAlive = true, IsFullyKnown = true, DiplomaticState = "Peace" }
                    },
                    Grievances = new List<GrievanceDto>
                    {
                        new()
                        {
                            Index = g.Index,
                            AggrievedEmpireIndex = g.AggrievedEmpireIndex,
                            OffenderEmpireIndex = g.OffenderEmpireIndex,
                            GrievanceType = g.GrievanceType,
                            Status = "Renounced",
                            Renounced = true,
                            OverridedByDemand = false,
                            LinkedDemandIndex = 0 - 1,
                            TurnCreated = g.TurnCreated,
                            MaxDuration = g.MaxDuration,
                            TargetGainType = g.TargetGainType,
                            TargetTerritoryIndex = g.TargetTerritoryIndex
                        }
                    }
                }
            };
        }

        private static EmpireCompleteHumanView BuildBaseView(int turn) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr18-g",
                LoadId = "sr18-l",
                EmpireIndex = 0,
                Turn = turn,
                SandboxFrame = 9100,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 1 } }
            },
            Economy = new EconomyAndResourcesState { MoneyStockExact = 500m, InfluenceStockExact = 500m },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 1,
                        OtherIsAlive = true,
                        IsFullyKnown = true,
                        DiplomaticState = "Peace",
                        IsAtWar = false
                    }
                }
            }
        };

        private static string FindRepoRoot()
        {
            string dir = AppContext.BaseDirectory;
            for (int i = 0; i < 10 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "docs", "RouteProofMatrix-411.csv"))) return dir;
                dir = Path.GetDirectoryName(dir) ?? string.Empty;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/RouteProofMatrix-411.csv.");
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
