using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator;

public static partial class ArchitectureUnitTests
{
    private static void RunDynamicDiplomacyTests(Action<string, Action> Run)
    {
        static EmpireCompleteHumanView Snapshot()
        {
            var v = BuildBaseEra1View();
            v.Meta.Turn = 39;
            v.Meta.KnownFameStandings = new() { new() { EmpireIndex = 1 } };
            v.Diplomacy.MajorRelations = new()
            {
                new() { OtherEmpireIndex = 1, DiplomaticState = "Peace", ActiveAgreements = "OpenBorder",
                    ViewerAccess = new() { ViewerEmpireIndex = 0, PartnerEmpireIndex = 1, ProposalTimeoutEndTurn = 41 },
                    ExternalTrade = new() { Offers = { new() { ResourceType = "Resource11", ResourceName = "Luxury11", PurchasedCount = 1 } } } }
            };
            v.Diplomacy.KnownMinorFactions = new()
            {
                new() { MinorEmpireIndex = 5, Name = "Contact", Status = "Zenith", CurrentPermission = "AllowInvestment",
                    PatronageLevelApplied = 0, PatronageLevelForScore = 1, RemainingLifeTurns = 3.75f, DeclineThresholdTurns = 4,
                    EnactedTreatiesKnown = true, MoneyInvestmentLevel = 0, InfluenceInvestmentLevel = 2,
                    PatronageGroups = new() { new() { Level = 2, RequiredStock = 31, RequiredShare = 0.375f,
                         Treaties = new() { "CulturalExchange" } } } }
            };
            return v;
        }
        Run("Treaty intent, exact price and submission checks follow the current game catalog", () =>
        {
            var view=Snapshot();
            view.Meta.BridgeVersion=ArenaRelease.Current;
            var peer=view.Diplomacy.KnownMinorFactions.Single();
            peer.CurrentPermission="None";
            peer.PatronizeFailures="NotInContactWithMinor";
            peer.LiveTreatyQuotes=true;
            peer.EnactTreatyFailures=["OtherTreaty=None","AdditionalTreaty=None"];
            peer.EnactTreatyCostsExact=[39m,0m];
            view.Diplomacy.MinorTreatyNames=["AdditionalTreaty","OtherTreaty"];
            GameActionCommandDto? Choose(string name)=>SimulationOrderToolHandler.TranslateToBridgeCommand(
                "treaty-review","minor_action",new(){{"op","treaty"},{"minorId","5"},{"treaty",name}},view).Cmd;
            var cmd=Choose("  additionalTreaty  ");
            Assert(cmd!=null && cmd.Parameters["treaty"]=="AdditionalTreaty" && cmd.Parameters["treatyInfluence"]=="0",
                "Newly exposed treaty or genuine zero quote was lost.");
            string? Check()=>SimulationOrderToolHandler.ValidateAgainstLiveState(cmd!,view);
            Assert(Check()==null && Choose("OpenContact")==null && Choose("Count")==null &&
                Choose("1")==null && Choose("")==null,"Legacy advice overrode the native treaty selection.");
            peer.EnactTreatyFailures[1]="AdditionalTreaty=NotEnoughInfluence";
            Assert(Check()?.Contains("NotEnoughInfluence")==true,"Native rejection bypassed.");
            peer.EnactTreatyFailures[1]="AdditionalTreaty=None";
            peer.EnactTreatyCostsExact[1]=null;
            Assert(Check()?.Contains("MinorQuoteUnavailable")==true,"Missing price treated as free.");
            peer.EnactTreatyCostsExact[1]=0m;
            peer.EnactTreatyFailures.Add("AdditionalTreaty=None");
            Assert(Check()?.Contains("MinorQuoteUnavailable")==true,"Ambiguous quote accepted.");
            peer.EnactTreatyFailures.RemoveAt(2);
            view.Diplomacy.MinorTreatyNames.Add("additionalTREATY");
            Assert(Choose("AdditionalTreaty")==null && Check()?.Contains("InvalidMinorTreaty")==true,
                "Ambiguous catalog match accepted.");
            view.Diplomacy.MinorTreatyNames=null!;
            Assert(Choose("AdditionalTreaty")==null && Check()?.Contains("InvalidMinorTreaty")==true,
                "A missing catalog was replaced with default names.");
        });

        Run("Diplomacy | crossing rights belong to the viewer and timeout ends at the reported turn", () =>
        {
            var v = Snapshot();
            var r = v.Diplomacy.MajorRelations[0];
            string Read() => EnginePanelInspector.FormatEmbassyAccess(v, r, false);
            Assert(Read().Contains("CrossTerritory=False") && Read().Contains("ProposalTimeoutEnds=T41") &&
                   LiveMapDatabase.ClassifyForeignBorderStatus(v, 1) == "ClosedBorders", "False replaced by a label.");
            r.ViewerAccess.CanCrossTerritory = true;
            v.Meta.Turn = 41;
            Assert(!Read().Contains("Timeout") && LiveMapDatabase.ClassifyForeignBorderStatus(v, 1) == "OpenBorders",
                "Access or turn did not refresh.");
            r.ViewerAccess.ViewerEmpireIndex = 3;
            Assert(Read().Length == 0 && DiplomaticViewerRules.HasPrivateDiplomacyRows(v), "Another viewer's embassy is private.");
            r.ViewerAccess = null!;
            Assert(Read().Length == 0, "Legacy snapshots cannot supply these fields.");
        });

        Run("Embassy | a counteroffer fee is owed only by the current signer, with zero distinct from unknown", () =>
        {
            var r = Snapshot().Diplomacy.MajorRelations[0];
            float Fee() => DiplomaticViewerRules.SigningMoneyCost(0, r, "SignAgreement");
            Assert(Fee() < 0, "Missing proposal was priced as free.");
            var p = r.PendingAgreementProposition = new()
                { Status = "Proposed", InitiatorEmpireIndex = 1, SignerEmpireIndex = 0, Bribe = 12.5f };
            Assert(Fee() == 0, "Optional counter price was charged up front.");
            p.Status = "Countered";
            Assert(Fee() == 12.5f, "Actual counter payment was lost.");
            p.SignerEmpireIndex = 1;
            Assert(Fee() < 0, "A different signer was billed.");
            var option = new DiplomaticActionOptionDto();
            Assert(EnginePanelInspector.DiplomaticSupport(option) == "unknown", "Missing preview appeared as zero.");
            option.HasWarSupportPreview = true;
            Assert(EnginePanelInspector.DiplomaticSupport(option)=="unknown","Missing amount appeared as zero.");
            option.MyWarSupportGain=0;option.MyWarSupportGainExact=0m;
            Assert(EnginePanelInspector.DiplomaticSupport(option) == "0", "Confirmed zero hidden.");
        });

        Run("Independent Peoples | actual thresholds, enacted treaties and speed-dependent life condition", () =>
        {
            var v = Snapshot();
            var m = v.Diplomacy.KnownMinorFactions[0];
            string Panel() => EnginePanelInspector.InspectPanel(v, "minors", null);
            string current = Panel();
            Assert(current.Contains("Stock>=31 & Share>=37.5%") && current.Contains("RemainingLife < 4t") &&
                current.Contains("3.75") && current.Contains("CulturalExchange"), "Lost the specific definition or real lifetime.");
            m.PatronageGroups.Clear();
            m.EnactedTreaties.Add("Puppet");
            m.DeclineThresholdTurns = -1;
            current = Panel();
            Assert(!current.Contains("RemainingLife <") && !current.Contains("Stock>=") && current.Contains("Active treaties=[Puppet]"),
                "Missing data must not turn into fixed campaign values.");
        });

        Run("Diplomacy | spending and unrelated changes cannot confirm a trade, stream or treaty", () =>
        {
            var first = Snapshot();
            var next = Snapshot();
            next.Economy.InfluenceStock -= 12;
            next.Economy.MoneyStock -= 27;
            var m = next.Diplomacy.KnownMinorFactions[0];
            m.MyPatronageNet = 75;
            m.EnactedTreaties.Add("Puppet");
            OrderOutcomeKind Verify(string type) => SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, new()
            {
                ActionType = type,
                Parameters = new() { ["otherEmpireIndex"] = "1", ["resourceType"] = "Resource11", ["count"] = "2",
                    ["minorEmpireIndex"] = "5", ["treaty"] = "CulturalExchange", ["moneyInvestment"] = "High",
                    ["influenceInvestment"] = "None", ["currency"] = "Money", ["investment"] = "High" }
            }, new() { Succeeded = true, OrderResponse = "Valid" }, first, next).Outcome;

            foreach (var action in new[] { "trade_resource", "clear_bought_trade", "minor_treaty", "patronize_minor", "set_patronage_levels" })
                Assert(Verify(action) == OrderOutcomeKind.PendingOrUnverified, $"Misattributed {action}.");
            m.MoneyInvestmentLevel = 3;
            Assert(Verify("patronize_minor") == OrderOutcomeKind.Applied &&
                Verify("set_patronage_levels") == OrderOutcomeKind.PendingOrUnverified, "Both requested tiers are required.");
            m.InfluenceInvestmentLevel = 0;
            m.EnactedTreaties.Add("CulturalExchange");
            var offer = next.Diplomacy.MajorRelations[0].ExternalTrade.Offers[0];
            offer.PurchasedCount = 2;
            Assert(Verify("set_patronage_levels") == OrderOutcomeKind.Applied && Verify("minor_treaty") == OrderOutcomeKind.Applied &&
                Verify("trade_resource") == OrderOutcomeKind.Applied, "Matching bilateral changes ignored.");
            offer.PurchasedCount = 0;
            Assert(Verify("clear_bought_trade") == OrderOutcomeKind.Applied, "Zero licenses were ignored.");
        });
    }
}
