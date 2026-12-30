using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunProposalParityTests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView View()
        {
            var v = BuildBaseEra1View();
            v.Meta.EmpireIndex = 1;
            v.Meta.GameId = "proposal";
            v.Meta.LoadId = "first-load";
            v.Meta.BridgeVersion = "0.6.13";
            v.Meta.NumberOfMajorEmpires = 4;
            v.Meta.KnownFameStandings = new() { new() { EmpireIndex = 1, IsSelf = true }, new() { EmpireIndex = 2 } };
            v.Diplomacy.MajorRelations = new() { new() { OtherEmpireIndex = 2, OtherIsAlive = true, DiplomaticState = "Peace" } };
            return v;
        }

        Run("Proposal replies agree across the hard lock, menu, validation, and dynamic tool selection", () =>
        {
            foreach (bool treaty in new[] { false, true })
            {
                var v = View();
                var r = v.Diplomacy.MajorRelations[0];
                string suffix = treaty ? "Treaty" : "Agreement";
                if (treaty)
                    r.PendingTreatyPropositions.Add(new()
                    {
                        TreatyType = "EndCrisis", PropositionStatus = "Countered", InitiatorEmpireIndex = 1, SignerEmpireIndex = 1
                    });
                else
                    r.PendingAgreementProposition = new()
                    {
                        Category = "Military", Status = "Countered", InitiatorEmpireIndex = 1, SignerEmpireIndex = 1
                    };
                r.AvailableActions = new()
                {
                    new() { Action = "Sign" + suffix, IsAvailable = true, CanAfford = false },
                    new() { Action = "Ignore" + suffix, IsAvailable = true, CanAfford = true },
                    new() { Action = "Counter" + suffix, IsAvailable = true, CanAfford = true },
                    new() { Action = "Insult" + suffix, IsAvailable = true, CanAfford = true, FailureFlags = "WrongTreatyStatus" }
                };
                string? Validate(string verb) => SimulationOrderToolHandler.ValidateAgainstLiveState(new()
                {
                    ActionType = "diplomatic_action", Parameters = new() { ["action"] = verb + suffix, ["otherEmpireIndex"] = "2" }
                }, v);
                bool Mounted() => ActionAvailabilityEvaluator.EvaluateToolAvailability("diplomacy", v).IsAvailable;
                var gate = MandatoryDecisionService.EvaluateAll(v).Single(g => g.Category == "DiplomaticProposal");
                var panel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
                string reply = "action=\"Ignore" + suffix + "\"";
                Assert(Mounted() && panel.Contains(reply) && gate.ShortPromptLine.Contains(reply) && Validate("Ignore") == null,
                    "The original sender can respond to a counteroffer.");
                foreach (string verb in new[] { "Sign", "Counter", "Insult" })
                    Assert(Validate(verb) != null && !panel.Contains(verb + suffix) && !gate.ShortPromptLine.Contains(verb + suffix),
                        "Unconfirmed response advertised or dispatched.");
                if (treaty) r.PendingTreatyPropositions[0].SignerEmpireIndex = 2;
                else r.PendingAgreementProposition.SignerEmpireIndex = 2;
                Assert(!Mounted() && Validate("Ignore") != null &&
                    MandatoryDecisionService.EvaluateAll(v).All(g => g.Category != "DiplomaticProposal"),
                    "An outbound proposal cannot be answered on behalf of the other signer.");
                r.AvailableActions.Clear();
                Assert(Validate("Sign") != null, "No affirmative action row.");
            }
        });

        Run("Diplomacy filters private drafts, target mismatches and sender-only gift limits", () =>
        {
            var v = View();
            var s = new SurrenderPropositionDto
            {
                WinnerEmpireIndex = 2, LoserEmpireIndex = 1, EmpireToFill = 2, Status = "Filling",
                PoolAllocationIndex = 0, IsForced = true, WinnerWarScore = 7182
            };
            v.Diplomacy.SurrenderPropositions.Add(s);
            string Panel() => EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v) && !Panel().Contains("7182") &&
                !ActionAvailabilityEvaluator.EvaluateToolAvailability("surrender_terms", v).IsAvailable &&
                MandatoryDecisionService.EvaluateAll(v).All(g => g.Category != "ForcedSurrender"),
                "An opponent's draft cannot create a visible action or lock.");
            s.Status = "Proposed";
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(v) && Panel().Contains("7182"),
                "Submitted terms must be visible to the recipient.");
            Assert(!SimulationOrderToolHandler.FormatSurrenderTermsFailureEcho(new() { ["otherEmpireIndex"] = "3" }, v).Contains("7182"),
                "Failure diagnostics returned terms for the wrong partner.");
            var gift = new GiftPropositionDto
            {
                GiftPropositionIndex = 1, InitiatorEmpireIndex = 2, OtherEmpireIndex = 1, Status = "Proposed",
                MoneyMax = -1, InfluenceMax = -1, MoneyCurrent = 5791
            };
            v.Diplomacy.PendingGifts.Add(gift);
            Assert(!DiplomaticViewerRules.HasPrivateDiplomacyRows(v) && Panel().Contains("5791"),
                "Recipient must see a submitted gift.");
            gift.MoneyMax = 99112;
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v), "Sender stock was exposed.");
            gift.MoneyMax = -1;
            gift.OtherEmpireIndex = 3;
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v) && !Panel().Contains("5791"), "Third-party gift was exposed.");
            v.Diplomacy.PendingGifts.Clear();
            v.Diplomacy.MajorRelations[0].PendingAgreementProposition =
                new() { Status = "Proposed", InitiatorEmpireIndex = 3, SignerEmpireIndex = 1 };
            Assert(DiplomaticViewerRules.HasPrivateDiplomacyRows(v), "A wrong-relation proposal crossed the viewer boundary.");
        });

        Run("Proposal ledger uses the load identity and unavailable trade offers cannot reach the engine", () =>
        {
            var v = View();
            var ledger = new IncomingDemandProjector();
            ledger.RecordOutgoingProposal(1, 2, "ProposeCulturalAgreement", v.Meta.Turn, v);
            Assert(ledger.FormatViewerOutgoingProposalsSection(1, v).Contains("unknown Inf"), "A missing quote became free.");
            v.Meta.LoadId = "reload";
            Assert(ledger.FormatViewerOutgoingProposalsSection(1, v).Length == 0, "Ledger crossed a reload.");
            string? Validate(string kind, string resource) => SimulationOrderToolHandler.ValidateAgainstLiveState(new()
            {
                ActionType = kind, Parameters = new() { ["otherEmpireIndex"] = "2", ["resourceType"] = resource, ["count"] = "1" }
            }, v);
            v.Diplomacy.MajorRelations[0].ExternalTrade = new()
            {
                Offers = new() { new() { ResourceType = "Resource15", ResourceName = "Luxury15", PurchasedCount = 1 } }
            };
            Assert(Validate("trade_resource", "Resource16")?.Contains("TradeOfferNotFound") == true &&
                Validate("clear_bought_trade", "Resource15,Resource16") != null &&
                Validate("clear_bought_trade", "Resource15") != null,
                "A trade must refer only to offers or licenses for this partner.");
        });
    }
}
