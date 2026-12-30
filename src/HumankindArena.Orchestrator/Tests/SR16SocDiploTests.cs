using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-16 Diplomacy remaining 34 unsampled-field live-readiness audit suite (SR14_2795_coverage_snapshot.json):
    /// - SR16-SocDiplo-1: GiftPropositionDto (10), OwnGiftDraftDto (7), and GiftDraft (1) wiring in GiftCandidates.cs plus configure_gift next-frame / paired action_views hooks.
    /// - SR16-SocDiplo-2: DiplomaticActionOptionDto.MoneyCost{,Exact} (#379 POSSIBLE_BUG confirmed intentional via DiplomacyActionCostFacts.cs) and SurrenderDemandTermDto.ConversionGain{,Exact} end-to-end chain.
    /// - SR16-SocDiplo-3: GrievanceDto.OriginalVictimEmpireIndex, RentArmyPatronageBonusExact (AllowInvestment &amp;&amp; RentArmy IL gate), and Puppet-only MinorCompetitorTreatyDto.
    /// - SR16-SocDiplo-4: Line-cap, pure-LF, no-BOM, secret-free, and strict purity across audited Bridge files and SR16SocDiploTests.cs.
    /// </summary>
    public static class SR16SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR16-SocDiplo-1: Gift proposition/draft (18 fields) and configure_gift paired action_views hooks stay wired", () =>
            {
                string root = FindRepoRoot();
                string gift = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "GiftCandidates.cs"), Utf8NoBom);
                foreach (string tok in new[]
                {
                    "proposal=new GiftPropositionDto", "Review=GiftSeal(",
                    "InitiatorEmpireIndex=", "OtherEmpireIndex=", "IsInitiator=",
                    "Status=status", "ProposedAtTurn=", "MoneyExact=", "InfluenceExact=",
                    "MoneyCurrent=", "InfluenceCurrent=", "AvailableEntities=",
                    "return new OwnGiftDraftDto", "Sender=", "Recipient=",
                    "Money=money", "Influence=influence", "CancelOnly=", "Entities=",
                    "relation.GiftDraft=DiplomacyL1Access.OwnDraft(",
                    "view.Diplomacy.PendingGifts.Add(posted);"
                })
                {
                    Assert(gift.Contains(tok, StringComparison.Ordinal), "GiftCandidates.cs missing token: " + tok);
                }

                string handler = File.ReadAllText(
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "SimulationOrderToolHandler.cs"),
                    Utf8NoBom);
                Assert(handler.Contains("\"configure_gift\"", StringComparison.Ordinal) &&
                       handler.Contains("\"configure_surrender_terms\"", StringComparison.Ordinal) &&
                       handler.Contains("\"minor_treaty\"", StringComparison.Ordinal) &&
                       handler.Contains("\"patronize_minor\"", StringComparison.Ordinal) &&
                       handler.Contains("RecordActionView(", StringComparison.Ordinal),
                    "SimulationOrderToolHandler.cs missing diplomacy/gift/minor next-frame or RecordActionView hook.");
            });

            run("SR16-SocDiplo-2: MoneyCost{,Exact} non-bug contract and Surrender ConversionGain{,Exact} chain stay intact", () =>
            {
                string root = FindRepoRoot();
                string costFacts = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyActionCostFacts.cs"), Utf8NoBom);
                Assert(costFacts.Contains("EmbassyBinding.SigningTransfer(meta, relation, action.ToString());", StringComparison.Ordinal) &&
                       costFacts.Contains("if (option?.Action != nameof(SimDiplomaticAction.ProposeGift)) continue;", StringComparison.Ordinal) &&
                       costFacts.Contains("option.MoneyCostExact = draft.Money;", StringComparison.Ordinal) &&
                       costFacts.Contains("option.MoneyCost = (float?)draft.Money;", StringComparison.Ordinal),
                    "DiplomacyActionCostFacts.cs lost expected MoneyCost/MoneyCostExact contract (countered signing transfer or GiftDraft only).");

                string diplo = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.cs"), Utf8NoBom);
                string bind = File.ReadAllText(Path.Combine(root, "src", "PlayerScope", "BridgeGuard", "SurrenderBinding.cs"), Utf8NoBom);
                string readout = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "SurrenderReadout.cs"), Utf8NoBom);
                string demandResp = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "DemandResponses.cs"), Utf8NoBom);

                Assert(diplo.Contains("ConversionGain = d.Validity ? null : NativeValue.Number(d.ConversionValidityGain)", StringComparison.Ordinal) &&
                       diplo.Contains("ConversionGainExact = d.Validity ? null : NativeValue.Exact(d.ConversionValidityGain)", StringComparison.Ordinal),
                    "DiplomacyAndMinorExtractor.cs lost DemandDto ConversionGain extraction.");
                Assert(bind.Contains("term.ConversionGain=d.ConversionGain;", StringComparison.Ordinal) &&
                       bind.Contains("term.ConversionGainExact=d.ConversionGainExact;", StringComparison.Ordinal),
                    "SurrenderBinding.cs lost ConversionGain forwarding.");
                Assert(readout.Contains("term.ConversionGainExact", StringComparison.Ordinal) &&
                       demandResp.Contains("d.ConversionGainExact", StringComparison.Ordinal),
                    "CliHost lost ConversionGain rendering.");
            });

            run("SR16-SocDiplo-3: OriginalVictimEmpireIndex, RentArmyPatronageBonusExact, and Puppet-only competitor treaties stay wired", () =>
            {
                string root = FindRepoRoot();
                string diplo = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.cs"), Utf8NoBom);
                string minors = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.Minors.cs"), Utf8NoBom);

                Assert(diplo.Contains("OriginalVictimEmpireIndex = g.OriginalVictimIndex >= 0 && (g.OriginalVictimIndex == me.EmpireIndex ||", StringComparison.Ordinal) &&
                       diplo.Contains("DiplomaticViewerRules.KnowsMajor(view.Meta, g.OriginalVictimIndex))", StringComparison.Ordinal),
                    "GrievanceDto.OriginalVictimEmpireIndex must stay FoW-gated on KnowsMajor.");

                Assert(minors.Contains("bool canRent = allowInvest && (viewerPerm & MinorPermission.RentArmy) != 0;", StringComparison.Ordinal) &&
                       minors.Contains("RentArmyPatronageBonusExact = canRent ? ReadMinorBonus(MinorL1Fields.GetPatronageBonusForRentArmy", StringComparison.Ordinal),
                    "RentArmyPatronageBonusExact must stay gated on AllowInvestment && RentArmy.");

                Assert(minors.Contains("minor.RelationPerMajorEmpire[e].IsEnacted(MinorTreaty.Puppet)", StringComparison.Ordinal) &&
                       minors.Contains("Treaty = MinorTreaty.Puppet.ToString()", StringComparison.Ordinal) &&
                       minors.Contains("KnownMajorEmpireIndices = knownPuppetHolders", StringComparison.Ordinal),
                    "MinorCompetitorTreatyDto must expose only public MinorTreaty.Puppet overlord.");
            });

            run("SR16-SocDiplo-4: SR-16 audited files satisfy line-cap, pure-LF, no-BOM, secret-free, and strict purity", () =>
            {
                string root = FindRepoRoot();
                string[] files =
                {
                    Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "GiftCandidates.cs"),
                    Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyActionCostFacts.cs"),
                    Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.Minors.cs"),
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR16SocDiploTests.cs")
                };
                string[] forbidden = { "?? " + "0", "?? " + "int.MaxValue", ".GetValueOrDefault" + "()", "sk-" + "st-" };
                var silentCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);

                foreach (string path in files)
                {
                    Assert(File.Exists(path), "Missing audited file: " + path);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), path + " must not have UTF-8 BOM.");
                    Assert(Array.IndexOf(raw, (byte)0x0D) < 0, path + " must use pure LF.");
                    string text = Utf8NoBom.GetString(raw);
                    int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
                    Assert(lines <= 1000, path + " exceeds 1,000 lines (" + lines + ").");
                    foreach (string tok in forbidden)
                    {
                        Assert(!text.Contains(tok, StringComparison.Ordinal), path + " contains forbidden token.");
                    }
                    Assert(!silentCatch.IsMatch(text), path + " contains silent empty catch block.");
                }
            });
        }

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
