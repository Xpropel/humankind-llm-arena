using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDiplomaticViewerParityTests(Action<string, Action> Run)
    {
        RunTreatyReply283(Run);
        Run("Diplomacy. Proposal terms are conditional, direct changes stay immediate", () =>
        {
            foreach (string action in new[] { "ProposeAllianceTreaty", "ProposeEndWarTreaty", "ProposeEndCrisisTreaty",
                "CounterTreaty", "ProposeEconomicalAgreement", "ProposeCulturalAgreement",
                "ProposeInformationAgreement", "ProposeMilitaryAgreement", "CounterAgreement" })
            {
                var row = new DiplomaticActionOptionDto { Action = action };
                Assert(EnginePanelInspector.FormatDiplomaticActionDestinationTag(row).Length == 0,
                    "Missing native terms became a forecast.");
                row.DestinationState = "ObservedState";
                row.DestinationAgreements = "ObservedLevels";
                string label = EnginePanelInspector.FormatDiplomaticActionDestinationTag(row);
                Assert(label.Contains("StateIfSigned=`ObservedState`") && label.Contains("AgreementsIfSigned=`ObservedLevels`") &&
                    !label.Contains("NextState") && !label.Contains("NextAgreements"), action + " implied immediate acceptance.");
                row.Action = "SignTreaty";
                label = EnginePanelInspector.FormatDiplomaticActionDestinationTag(row);
                Assert(label.Contains("NextState=`ObservedState`") && label.Contains("NextAgreements=`ObservedLevels`"),
                    "A direct signature lost its destination.");
            }
        });

        Run("Diplomacy. The tooltip reads both native results and checks the same offer", () =>
        {
            string source = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs");
            string facts = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyActionCostFacts.cs");
            string access = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");
            Assert(!source.Contains("da.Destination") && facts.Contains("state = update.StateTypeUpdate;") &&
                facts.Contains("dest = update.AgreementsUpdate;") && facts.Contains("live.CanBeSignedBy(viewer.EmpireIndex)") &&
                facts.Contains("turn == live.TurnWhenProposed") && facts.Contains("price == NativeValue.ExactPrice(live.Bribe)") &&
                access.Contains("right == viewerEmpireIndex && left == otherEmpireIndex"),
                "A missing or stale offer reused the unwritten AI fields or another partner's terms.");
        });

        Run("Diplomacy. Every viewer sees exactly the demands involving them and an identified counterparty", () =>
        {
            for (int me = 0; me < 4; me++)
            {
                int known = (me + 1) % 4;
                var meta = Batch2BaseView(me).Meta;
                meta.KnownFameStandings.Clear();
                meta.KnownFameStandings.Add(new FameStandingDto { EmpireIndex = known, IsAlive = true });
                for (int owner = -1; owner <= 4; owner++)
                for (int from = -1; from <= 4; from++)
                for (int to = -1; to <= 4; to++)
                {
                    bool expected = owner == from && ((from == me && to == known) || (from == known && to == me));
                    Assert(DiplomaticViewerRules.CanReadDemand(meta, owner, from, to) == expected,
                        $"Viewer {me}, demand pool {owner}, initiator {from}, target {to}.");
                }
                Assert(DiplomaticViewerRules.KnownMajorOrUnknown(meta, known) == known &&
                       DiplomaticViewerRules.KnownMajorOrUnknown(meta, me) == me &&
                       DiplomaticViewerRules.KnownMajorOrUnknown(meta, (me + 2) % 4) == -1,
                    "International sessions must only identify self and known empires.");
            }
        });

        Run("Diplomacy. A break keeps state and current levels without predicting or reusing a downgrade", () =>
        {
            var v = Batch2BaseView(1);
            foreach (string track in new[] { "Economical", "Information", "Cultural", "Military" })
            {
                var row = new DiplomaticActionOptionDto { Action = "Break" + track + "Agreement", IsAvailable = true,
                    CanAfford = true, FailureFlags = "None", DestinationState = "Peace", DestinationAgreements = "StalePrediction" };
                var rel = new MajorDiplomaticRelationDto { CurrentLevels = new(), MaximumLevels = new(),
                    NextLevels = new(), AvailableActions = [row] };
                var prop = typeof(AgreementLevelsDto).GetProperty(track)!;
                prop.SetValue(rel.CurrentLevels, "Current");
                prop.SetValue(rel.MaximumLevels, "Cap");
                prop.SetValue(rel.NextLevels, "Upgrade");
                string rendered = EnginePanelInspector.FormatDiplomaticActionDestinationTag(row) +
                    EnginePanelInspector.CurrentAgreementHint(v, rel, row.Action);
                Assert(rendered.Contains("NextState=`Peace`") && rendered.Contains("Now=`Current`") &&
                    rendered.Contains("Limit=`Cap`") && rendered.Contains("Level after break unreported") &&
                    !rendered.Contains("StalePrediction") && !rendered.Contains("Upgrade") && !rendered.Contains("NextAgreements"),
                    "Break button inherited a guessed or upgraded level.");
            }
            string facts = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyActionCostFacts.cs");
            Assert(!facts.Contains("AgreementLevel - 1") && facts.Contains("destinationState = nativeState.ToString();"),
                "The bridge must not manufacture a level before the engine confirms a downgrade.");
        });

        Run("Diplomacy. Contact is independent from sight of minor territory and rental candidates", () =>
        {
            var view = Batch2BaseView(2);
            view.Map.ExploredTerritories = new()
            {
                new() { TerritoryIndex = 41, OwnerEmpireIndex = 7 },
                new() { TerritoryIndex = 42, OwnerEmpireIndex = -1 },
                new() { TerritoryIndex = 43, OwnerEmpireIndex = 8 }
            };
            Assert(DiplomaticViewerRules.KnownMinorTerritories(view, 7).SequenceEqual(new[] { 41 }),
                "A minor must have the same territory disclosure as the viewer's actual map.");
            Assert(!DiplomaticViewerRules.KnownMinorTerritories(view, 9).Any(),
                "Meeting another people cannot reveal its territory.");
            var army = new ArmyCompleteState { OwnerEmpireIndex = 7, ArmyGuid = 128, TileIndex = 35 };
            view.Military.VisibleForeignArmies.Add(army);
            Assert(DiplomaticViewerRules.VisibleMercenary(view, 7, 128, 35, true, false) == army,
                "Visible live rental candidates should remain available.");
            Assert(DiplomaticViewerRules.VisibleMercenary(view, 7, 128, 35, false, false) == null &&
                   DiplomaticViewerRules.VisibleMercenary(view, 7, 128, 35, true, true) == null &&
                   DiplomaticViewerRules.VisibleMercenary(view, 8, 128, 35, true, false) == null &&
                   DiplomaticViewerRules.VisibleMercenary(view, 7, 128, 36, true, false) == null &&
                   DiplomaticViewerRules.VisibleMercenary(view, 7, 129, 35, true, false) == null,
                "A rental quote must not reveal a hidden, stale, or unrelated force.");
            view.Military.VisibleForeignArmies.Clear();
            Assert(DiplomaticViewerRules.VisibleMercenary(view, 7, 128, 35, true, false) == null,
                "Missing live military data cannot authorize rental diagnostics.");
        });

        Run("End game. Hidden conditions stay absent from prompts, panels and mirrored timer/trigger fields", () =>
        {
            var view = Batch2BaseView(1);
            var end = view.Meta.EndGame;
            end.EndGameStatus = "NotEnded";
            end.TurnLimit = 48937;
            end.TriggeredConditionType = "PrivateCondition";
            end.Conditions.Add(new EndGameConditionDto
            {
                TypeName = "PrivateCondition", IsEnabled = true, IsTriggered = true, IsHidden = true, TurnLimit = 48937
            });
            end.Conditions.Add(new EndGameConditionDto { TypeName = "HiddenDisabled", IsHidden = true });
            end.Conditions.Add(new EndGameConditionDto { TypeName = "Pollution", IsEnabled = true });
            end.LastHumanStanding = new LastHumanStandingProgressDto
            {
                TotalMajorEmpireCount = 4, SovereignMajorEmpireCount = -1, OnlyOneSovereignRemains = true,
                PollutionTriggerEnabled = true, GlobalPollutionStock = 77, GlobalPollutionThreshold = 25899
            };
            string panel = EnginePanelInspector.FormatEndGameStatusLine(view);
            string prompt = Batch2LineContaining(Batch2Prompt(view), "- **End-Game Rules (engine truth)**");
            foreach (string rendered in new[] { panel, prompt })
            {
                foreach (string hidden in new[] { "PrivateCondition", "HiddenDisabled", "48937", "-1/4",
                    "ONLY ONE SOVEREIGN", "OnlyOneSovereignRemains=True" })
                    Batch2AssertNotContains(rendered, hidden, "Private or unsupported end-game fact leaked.");
                Batch2AssertContains(rendered, "Pollution", "Keep the public rule.");
                Batch2AssertContains(rendered, "77/25899", "Keep public pollution progress.");
            }
            Batch2AssertNotContains(panel, "sovereign=", "Pollution alone exposes no sovereign information.");
        });
    }
}
