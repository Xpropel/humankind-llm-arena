using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-15 IndependentReview-SR10-20261221 closure suite (R23, B07, B08):
    /// - SR15-SocDiplo-1 (R23): RemainingTurns=11 with InitialDuration=int.MaxValue has native duration and renders "11t (permanent initial)" (never "permanent"); int.MaxValue remaining stays "permanent" and 1_000_000_000/2_147_483_646 stay finite.
    /// - SR15-SocDiplo-2 (B07): NoCity legacy minor prints "Actionability: NONE — NoCity (patronage/treaty orders unavailable; combat-only)" FIRST, followed by retained legacy patronage/treaty rows verbatim while keeping costs suppressed and DeepR13D-1 untouched.
    /// - SR15-SocDiplo-3 (B08): Embassy Proposal Cooldown explicitly states native timer does not name proposal type and is not an incoming/pending offer when no proposition matches, clearly separated from incoming ([Actionable: accept/refuse]) and outbound ([Outgoing: no accept/refuse; awaiting peer]) pending propositions.
    /// - SR15-SocDiplo-4: Line-cap, BOM, EOL preservation, secret-free, and strict purity across SR-15 owned files.
    /// </summary>
    public static class SR15SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR15-SocDiplo-1: R23 renders finite remaining turns when InitialDuration is int.MaxValue", () =>
            {
                var mixed = new ActiveStatusDto { RemainingTurns = 11, InitialDuration = int.MaxValue };
                Assert(LateTelemetryInlineSummaries.HasNativeStatusDuration(mixed),
                    "RemainingTurns=11 with InitialDuration=int.MaxValue must report HasNativeStatusDuration=true.");
                string renderedMixed = LateTelemetryInlineSummaries.FormatActiveStatusDuration(mixed);
                Assert(renderedMixed == "11t (permanent initial)",
                    "Expected '11t (permanent initial)', got: " + renderedMixed);

                Assert(!LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue }) &&
                       LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = int.MaxValue, InitialDuration = int.MaxValue }) == "permanent",
                    "RemainingTurns=int.MaxValue must stay permanent.");
                Assert(LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 1_000_000_000, InitialDuration = 1_000_000_000 }) == "1000000000/1000000000t" &&
                       LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 2_147_483_646, InitialDuration = 2_147_483_646 }) == "2147483646/2147483646t",
                    "Large finite integers must stay finite.");
                Assert(!LateTelemetryInlineSummaries.HasNativeStatusDuration(new ActiveStatusDto { RemainingTurns = 0 - 1, InitialDuration = 8 }) &&
                       LateTelemetryInlineSummaries.FormatActiveStatusDuration(new ActiveStatusDto { RemainingTurns = 0 - 1, InitialDuration = 8 }) == "unknown",
                    "Negative RemainingTurns must stay unknown.");
            });

            run("SR15-SocDiplo-2: B07 places Actionability NONE first before retained legacy NoCity minor data", () =>
            {
                var rebel = new MinorFactionRelationDto
                {
                    MinorEmpireIndex = 7,
                    Name = "Rebels from the Brazilians",
                    IsPeaceful = false,
                    Status = "Young",
                    EraIndex = 5,
                    MyPatronageStock = 236f,
                    MyPatronageStockExact = 236m,
                    PatronageLevelApplied = 2,
                    PatronizeFailures = "NoCity",
                    EnactedTreatiesKnown = true,
                    EnactedTreatiesCount = 3,
                    EnactedTreaties = new List<string> { "OpenContact", "TradingCharter", "ProfitSharing" },
                    LiveTreatyQuotes = true,
                    TerritoryIndices = new List<int>(),
                    CampRequests = new List<CampRequestDto>(),
                    EnactTreatyFailures = new List<string> { "OpenContact=NoCity", "TradingCharter=NoCity", "Assimilate=NoCity" },
                    EnactTreatyCostsExact = new List<decimal?> { 129m, 259m, 1035m }
                };

                Assert(!EnginePanelInspector.IsCitylessRebelMinor(rebel),
                    "DeepR13D-1 pin: IsCitylessRebelMinor must stay false when legacy treaties are present.");
                string detail = EnginePanelInspector.FormatMinorPatronagePanelDetail(rebel, 1500f, 1500m);
                const string actionabilityLead = "Current Actionability: NONE — NoCity** (no city settlement; new patronage/treaty orders unavailable:";
                int idxAction = detail.IndexOf(actionabilityLead, StringComparison.Ordinal);
                int idxLegacy = detail.IndexOf("Surviving Native Stock & Treaties (retained verbatim; engine validity not overridden)**: MyPatronageStock=`236`, PatronageLevelApplied=`2`, ActiveTreaties=[OpenContact, TradingCharter, ProfitSharing]", StringComparison.Ordinal);
                int idxTreaties = detail.IndexOf("NewEnactTreaties=[All 3 new enactments blocked: flags=`NoCity` — costs suppressed (NoCity); existing native treaties preserved below]", StringComparison.Ordinal);

                Assert(idxAction >= 0 && idxLegacy > idxAction && idxTreaties > idxLegacy,
                    "B07 must print Actionability NONE before retained legacy patronage and treaty rows:\n" + detail);
                Assert(!detail.Contains("cost=", StringComparison.Ordinal) &&
                       !detail.Contains("1035", StringComparison.Ordinal),
                    "B07 must suppress Influence costs for NoCity:\n" + detail);
            });

            run("SR15-SocDiplo-3: B08 separates Embassy Proposal Cooldown from incoming and outbound pending propositions", () =>
            {
                var view = BuildView(turn: 297, partner: 1, timeoutEndTurn: 299);
                var rel = view.Diplomacy.MajorRelations[0];
                string noPropAccess = EnginePanelInspector.FormatEmbassyAccess(view, rel, compact: false);
                Assert(noPropAccess.Contains("ProposalTimeoutEnds=T299", StringComparison.Ordinal) &&
                       noPropAccess.Contains("Embassy Proposal Cooldown / ProposalCooldownEnds=T299", StringComparison.Ordinal) &&
                       noPropAccess.Contains("native timer does not identify which proposal type triggered it", StringComparison.Ordinal) &&
                       noPropAccess.Contains("not an incoming/pending offer awaiting reply", StringComparison.Ordinal) &&
                       !noPropAccess.Contains("no pending proposal", StringComparison.OrdinalIgnoreCase),
                    "B08 no-proposition cooldown mismatch: " + noPropAccess);

                rel.PendingAgreementProposition = new DiplomaticPropositionDto
                {
                    Category = "Information",
                    Status = "Proposed",
                    InitiatorEmpireIndex = 1,
                    SignerEmpireIndex = 0,
                    TurnProposed = 297
                };
                string withPropAccess = EnginePanelInspector.FormatEmbassyAccess(view, rel, compact: true);
                Assert(withPropAccess.Contains("separate from Pending Propositions listed below", StringComparison.Ordinal),
                    "B08 with-proposition cooldown mismatch: " + withPropAccess);

                view.LateWarTelemetry = new LateWarTelemetryDto
                {
                    ViewerEmpireIndex = 0,
                    Turn = 297,
                    SandboxFrame = 9100,
                    DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                    {
                        new() { OtherEmpireIndex = 1, TimeoutEndTurn = 299, NumberOfTurnsBeforeCanProposeAgain = 2, WarScoreGlobalMultiplierExact = 1m }
                    }
                };
                string inline = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 1);
                var sbPanel = new StringBuilder();
                LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbPanel, view.LateWarTelemetry, 1);
                string exhPanel = sbPanel.ToString();
                foreach (string s in new[] { inline, exhPanel })
                {
                    Assert(s.Contains("TimeoutEndTurn=`299` [ProposalCooldownEnds: can propose again after this turn; not an expiring treaty]", StringComparison.Ordinal) &&
                           s.Contains("[EmbassyProposalCooldown: target=E1; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer]", StringComparison.Ordinal),
                        "B08 late summary/panel mismatch: " + s);
                }

                string withoutButtons = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
                Assert(withoutButtons.Contains("No reply confirmed available", StringComparison.Ordinal) &&
                    !withoutButtons.Contains("[Actionable: accept/refuse]", StringComparison.Ordinal),
                    "B08 an incoming proposal alone must not imply two usable actions.");
                rel.AvailableActions.Add(new() { Action = "SignAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None" });
                rel.AvailableActions.Add(new() { Action = "IgnoreAgreement", IsAvailable = true, CanAfford = true, FailureFlags = "None" });
                string incomingDip = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
                Assert(incomingDip.Contains("[INCOMING — Awaiting YOUR response]** [Actionable: accept/refuse]", StringComparison.Ordinal),
                    "B08 incoming agreement must mark [Actionable: accept/refuse]:\n" + incomingDip);

                rel.PendingAgreementProposition.InitiatorEmpireIndex = 0;
                rel.PendingAgreementProposition.SignerEmpireIndex = 1;
                string outboundDip = EnginePanelInspector.InspectPanel(view, "diplomacy", "1");
                Assert(outboundDip.Contains("[OUTBOUND — Awaiting Empire #1's same-turn response before Turn End]** [Outgoing: no accept/refuse; awaiting peer]", StringComparison.Ordinal),
                    "B08 outbound agreement must mark [Outgoing: no accept/refuse; awaiting peer] (no fake cancel button):\n" + outboundDip);
            });

            run("SR15-SocDiplo-4: SR-15 owned files satisfy line-cap, BOM, EOL, secret-free, and strict purity", () =>
            {
                string root = FindRepoRoot();
                string[] lfFiles =
                {
                    Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "LateTelemetryInlineSummaries.cs"),
                    Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "LateWarTelemetryPanels.cs"),
                    Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "DiplomacyPanel.Compact.cs"),
                    Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.Minor.cs"),
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR15SocDiploTests.cs")
                };
                string crlfFile = Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.cs");
                string[] forbidden = { "?? " + "0", "?? " + "int.MaxValue", ".GetValueOrDefault" + "()", "sk-" + "st-" };
                var silentCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);

                foreach (string path in lfFiles.Append(crlfFile))
                {
                    Assert(File.Exists(path), "Missing owned file: " + path);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), path + " must not have UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
                    Assert(lines <= 1000, path + " exceeds 1,000 lines (" + lines + ").");
                    foreach (string tok in forbidden)
                    {
                        Assert(!text.Contains(tok, StringComparison.Ordinal), path + " contains forbidden token.");
                    }
                    Assert(!silentCatch.IsMatch(text), path + " contains silent empty catch block.");
                    if (path == crlfFile)
                    {
                        Assert(raw.Count(b => b == 0x0D) == raw.Count(b => b == 0x0A), path + " must preserve pure CRLF.");
                    }
                    else
                    {
                        Assert(Array.IndexOf(raw, (byte)0x0D) < 0, path + " must use pure LF.");
                    }
                }

                string selfText = File.ReadAllText(lfFiles.Last(), Utf8NoBom);
                Assert(!selfText.Contains("= " + "-1", StringComparison.Ordinal), "SR15SocDiploTests.cs must stay free of negative-one literals.");
            });
        }

        private static EmpireCompleteHumanView BuildView(int turn, int partner, int timeoutEndTurn) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr15-g",
                LoadId = "sr15-l",
                EmpireIndex = 0,
                Turn = turn,
                SandboxFrame = 9100,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new()
                {
                    new() { EmpireIndex = 1 },
                    new() { EmpireIndex = 2 },
                    new() { EmpireIndex = 3 }
                }
            },
            Diplomacy = new DiplomacyCompleteState
            {
                MajorRelations = new()
                {
                    new()
                    {
                        OtherEmpireIndex = partner,
                        OtherIsAlive = true,
                        IsFullyKnown = true,
                        DiplomaticState = "Peace",
                        ViewerAccess = new EmbassyAccessDto
                        {
                            ViewerEmpireIndex = 0,
                            PartnerEmpireIndex = partner,
                            ProposalTimeoutEndTurn = timeoutEndTurn
                        }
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
