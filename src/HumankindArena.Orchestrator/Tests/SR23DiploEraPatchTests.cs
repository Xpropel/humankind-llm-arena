using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-23 Diplomacy / Cultures / [L2.1] feedback closure suite (diplo-era-eng):
    /// - SR23-DiploEra-1 (SR22-A FB#1/#7): allow_ally panel & SurrenderEvidence clarify private/unmounted
    ///   ally/vassal editor limitation and non-aggregated liege WarScore (zero fabricated WS math).
    /// - SR23-DiploEra-2 (SR22-B FB#3): cultures panel usage guidance and AffinityChoicePanel.Guide expose
    ///   IndustryMode/ScienceMode yield-diversion effect text without hardcoded multipliers.
    /// - SR23-DiploEra-3 (SR22-B FB#4): MandatoryDecisionService emits [HARD LOCK] for incoming EndWar
    ///   treaty proposals, and [L2.1] clarifies turn-start snapshot timing for mid-turn proposals.
    /// - SR23-DiploEra-4 (SR22-B FB#6): ProposeEndWarTreaty discloses unavailable InfCost modifier
    ///   breakdown when scalar cost > 0, while keeping missing-cost output empty.
    /// - SR23-DiploEra-5: Line caps, exact EOL (CRLF vs LF), zero BOM, and zero secrets across SR-23 files.
    /// </summary>
    public static class SR23DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR23-DiploEra-1 (SR22-A FB#1/#7): allow_ally panel and SurrenderEvidence clarify unmounted ally/vassal editor", () =>
            {
                var before = BuildWarView(turn: 357, frame: 100);
                var after = BuildWarView(turn: 357, frame: 105);
                before.Diplomacy.MajorRelations[0].AvailableActions.Add(new DiplomaticActionOptionDto
                {
                    Action = "AllowToForceOtherToSurrenderToAlly", IsAvailable = true, CanAfford = true, FailureFlags = "None"
                });
                string panel = EnginePanelInspector.InspectPanel(before, "diplomacy", "2");
                Assert(panel.Contains("takes no third-party ally/vassal ID", StringComparison.Ordinal) &&
                       panel.Contains("opens a private `ForcedOtherToSurrenderProposition` on E2's embassy with Winner=E2, Loser=YOU", StringComparison.Ordinal) &&
                       panel.Contains("does not grant an editor to a third-party vassal/ally", StringComparison.Ordinal) &&
                       panel.Contains("add vassal-held captures to your `WarScore`", StringComparison.Ordinal),
                    "Diplomacy panel must report IL-verified allow_ally target-seat semantics:\n" + panel);

                var cmd = new GameActionCommandDto
                {
                    ActionId = "sr23-allow-ally",
                    ActionType = "configure_surrender_terms",
                    Parameters = new Dictionary<string, string> { ["otherEmpireIndex"] = "2", ["op"] = "allow_ally" }
                };
                var ticket = new GameActionResultDto { Succeeded = true, OrderType = "OrderDiplomaticAction", OrderResponse = "Valid", PostOrderResponse = "Valid" };
                var (outcome, fb) = SimulationOrderToolHandler.VerifySimulationStateDiffOutcome(0, cmd, ticket, before, after);
                Assert(outcome == OrderOutcomeKind.PendingOrUnverified &&
                       fb.Contains("AllowToForceOtherToSurrenderToAlly requested (request-only; recipient's private editor is outside your view)", StringComparison.Ordinal) &&
                       fb.Contains("does not grant an editor to a third-party vassal/ally", StringComparison.Ordinal) &&
                       fb.Contains("does not add vassal-held captures to your WarScore", StringComparison.Ordinal),
                    $"SurrenderEvidence allow_ally mismatch: {outcome} | {fb}");
            });

            run("SR23-DiploEra-2 (SR22-B FB#3): cultures panel and AffinityChoicePanel expose IndustryMode/ScienceMode effect text", () =>
            {
                var v = BuildWarView(turn: 95, frame: 200);
                v.EraAndCulture.AffinityOrientation = "Builder";
                v.EraAndCulture.AffinityTargets = new AffinityChoiceSet
                {
                    ViewerEmpireIndex = 0,
                    Turn = 95,
                    SandboxFrame = 200,
                    Ability = "builder_industry_mode",
                    Targets = new List<AffinityChoice>
                    {
                        new()
                        {
                            TargetId = 1820UL,
                            ToggledOn = false,
                            CooldownTurns = 0,
                            CooldownDuration = 5,
                            ActiveDurationMinimum = 1,
                            ActiveDurationMaximum = 5,
                            FailureFlags = "None"
                        }
                    }
                };
                v.Settlements.Add(new SettlementCompleteState
                {
                    SettlementGuid = 1820UL, Name = "Sidon", Status = "City", IsCapital = true, MainTerritoryIndex = 40
                });

                string cultures = EnginePanelInspector.InspectPanel(v, "cultures", null);
                string guide = AffinityChoicePanel.Guide(v);
                Assert(cultures.Contains("IndustryMode: diverts Science and Money toward Industry", StringComparison.Ordinal) &&
                       cultures.Contains("not pre-simulated pre-order", StringComparison.Ordinal) &&
                       guide.Contains("IndustryMode — diverts Science and Money toward Industry", StringComparison.Ordinal),
                    $"Builder mode effect text missing:\nGuide={guide}\nCultures:\n{cultures}");

                v.EraAndCulture.AffinityOrientation = "Scientist";
                v.EraAndCulture.AffinityTargets.Ability = "scientist_science_mode";
                string sciCultures = EnginePanelInspector.InspectPanel(v, "cultures", null);
                string sciGuide = AffinityChoicePanel.Guide(v);
                Assert(sciCultures.Contains("ScienceMode: diverts Industry and Money toward Science", StringComparison.Ordinal) &&
                       sciGuide.Contains("ScienceMode — diverts Industry and Money toward Science", StringComparison.Ordinal),
                    $"Scientist mode effect text missing:\nGuide={sciGuide}\nCultures:\n{sciCultures}");
            });

            run("SR23-DiploEra-3 (SR22-B FB#4): MandatoryDecisionService locks incoming EndWar proposal and [L2.1] notes mid-turn snapshot timing", () =>
            {
                var v = BuildWarView(turn: 97, frame: 300);
                v.Diplomacy.MajorRelations[0].PendingTreatyPropositions.Add(new PendingTreatyPropositionDto
                {
                    TreatyType = "EndWar",
                    PropositionStatus = "Proposed",
                    InitiatorEmpireIndex = 2,
                    SignerEmpireIndex = 0,
                    TurnProposed = 97
                });
                v.Diplomacy.MajorRelations[0].AvailableActions.Add(new DiplomaticActionOptionDto
                {
                    Action = "SignTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None"
                });
                v.Diplomacy.MajorRelations[0].AvailableActions.Add(new DiplomaticActionOptionDto
                {
                    Action = "IgnoreTreaty", IsAvailable = true, CanAfford = true, FailureFlags = "None"
                });

                var items = MandatoryDecisionService.EvaluateAll(v);
                Assert(items.Any(i => i.IsHardEngineLock && i.Category == "DiplomaticProposal" &&
                                      i.ShortPromptLine.Contains("End-War Peace Treaty", StringComparison.Ordinal)),
                    "Incoming EndWar treaty proposal must be a hard lock in MandatoryDecisionService.");

                var (prompt, _) = TurnPromptAssembler.Assemble(v, new ManualRepository());
                Assert(prompt.Contains("mid-turn incoming treaty (`EndWar`/etc.)", StringComparison.Ordinal) &&
                       prompt.Contains("enforce as hard locks before `end_turn`", StringComparison.Ordinal),
                    "[L2.1] must disclose turn-start snapshot timing for mid-turn treaty proposals.");
            });

            run("SR23-DiploEra-4 (SR22-B FB#6): ProposeEndWarTreaty discloses missing InfCost modifier breakdown only when cost > 0", () =>
            {
                string withCost = EnginePanelInspector.FormatDiplomaticActionDestinationTag(new DiplomaticActionOptionDto
                {
                    Action = "ProposeEndWarTreaty", IsAvailable = true, CanAfford = true,
                    InfluenceCost = 720f, InfluenceCostExact = 720m
                });
                string withoutCost = EnginePanelInspector.FormatDiplomaticActionDestinationTag(new DiplomaticActionOptionDto
                {
                    Action = "ProposeEndWarTreaty"
                });
                Assert(withCost.Contains("InfCostBreakdown=unavailable", StringComparison.Ordinal) &&
                       withCost.Contains("ProposalCooldownEnds", StringComparison.Ordinal),
                    "ProposeEndWarTreaty with positive InfCost must disclose missing breakdown: " + withCost);
                Assert(withoutCost.Length == 0,
                    "ProposeEndWarTreaty with missing cost/terms must stay empty: " + withoutCost);
            });

            run("SR23-DiploEra-5: Line caps, EOL parity, zero BOM, and zero secrets on SR-23 diplo-era-eng files", () =>
            {
                string root = FindRepoRoot();
                var targets = new (string Rel, int MaxLines, bool ExpectCrlf)[]
                {
                    ("src/HumankindArena.CliHost/Panels/MilitaryAndDiplomacyPanels.cs", 945, true),
                    ("src/HumankindArena.CliHost/Panels/ProgressionAndSocietyPanels.cs", 905, true),
                    ("src/HumankindArena.CliHost/Panels/AffinityChoicePanel.cs", 150, false),
                    ("src/HumankindArena.CliHost/Prompts/Sections/CoreAndEconomyPromptSection.cs", 970, true),
                    ("src/HumankindArena.CliHost/Panels/WarAndVassalPanels.cs", 970, false),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Diffs/SurrenderEvidence.cs", 500, false),
                    ("src/HumankindArena.Orchestrator/Tests/SR23DiploEraPatchTests.cs", 350, false)
                };
                var secret = new Regex(@"sk-" + @"st-");
                foreach (var (rel, maxLines, expectCrlf) in targets)
                {
                    byte[] raw = File.ReadAllBytes(Path.Combine(root, rel));
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), rel + " has UTF-8 BOM.");
                    string txt = Utf8NoBom.GetString(raw);
                    bool hasCr = txt.Contains('\r');
                    Assert(expectCrlf ? hasCr : !hasCr, $"{rel} EOL mismatch (expectCrlf={expectCrlf}).");
                    int count = txt.Split('\n').Length - (txt.EndsWith('\n') ? 1 : 0);
                    Assert(count <= maxLines, $"{rel} has {count}L > {maxLines}L cap.");
                    Assert(!secret.IsMatch(txt), rel + " matched secret prefix.");
                }
            });
        }

        private static EmpireCompleteHumanView BuildWarView(int turn, int frame) => new EmpireCompleteHumanView
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20",
                GameId = "sr23-g",
                LoadId = "sr23-l",
                EmpireIndex = 0,
                Turn = turn,
                SandboxFrame = frame,
                NumberOfMajorEmpires = 4,
                IsAlive = true,
                KnownFameStandings = new List<FameStandingDto> { new() { EmpireIndex = 0, IsSelf = true }, new() { EmpireIndex = 2 } }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 1000f, MoneyStockExact = 1000m, InfluenceStock = 1000f, InfluenceStockExact = 1000m },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = 0,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = 2,
                        OtherEmpireName = "Peer2",
                        IsFullyKnown = true,
                        OtherIsAlive = true,
                        IsAtWar = true,
                        DiplomaticState = "War",
                        WarScoreStatus = "Direct",
                        MyWarSupport = 60f,
                        TheirWarSupportKnown = true,
                        TheirWarSupport = 0f,
                        PendingTreatyPropositions = new List<PendingTreatyPropositionDto>(),
                        AvailableActions = new List<DiplomaticActionOptionDto>()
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
