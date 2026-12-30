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
    /// SR-11 SR09-BF#2 diplomacy proposal cooldown wording verification suite:
    /// - SR11-SocDiplo-1: FormatEmbassyAccess clarifies ProposalTimeoutEnds as ProposalCooldownEnds (not an expiring treaty) without inventing a proposal name, and omits both when elapsed.
    /// - SR11-SocDiplo-2: FormatDiplomacyLateSummary and AppendDiplomaticExhaustionAndLogs distinguish active, elapsed, and unknown negative-sentinel TimeoutEndTurn values while preserving existing pins.
    /// - SR11-SocDiplo-3: Inline CulturalProximity formatting preserves zero nested/extra backticks alongside active/elapsed cooldown labels, and existing test pins remain satisfied.
    /// - SR11-SocDiplo-4: Line-cap, pure-LF, no-BOM, secret-free, and strict-gate purity checks on SR-11 owned files.
    /// </summary>
    public static class SR11SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR11-SocDiplo-1: FormatEmbassyAccess clarifies ProposalTimeoutEnds as ProposalCooldownEnds and suppresses when elapsed", () =>
            {
                var view = BuildView(turn: 297, partner: 1, timeoutEndTurn: 299);
                var rel = view.Diplomacy.MajorRelations[0];
                string activeCompact = EnginePanelInspector.FormatEmbassyAccess(view, rel, compact: true);
                string activeFull = EnginePanelInspector.FormatEmbassyAccess(view, rel, compact: false);

                foreach (string rendered in new[] { activeCompact, activeFull })
                {
                    Assert(rendered.Contains("ProposalTimeoutEnds=T299", StringComparison.Ordinal),
                        "Must retain ProposalTimeoutEnds=T299 pin: " + rendered);
                    Assert(rendered.Contains("ProposalCooldownEnds=T299: can propose again after this turn; not an expiring treaty", StringComparison.Ordinal),
                        "Must clarify ProposalCooldownEnds meaning: " + rendered);
                    Assert(!rendered.Contains("no pending proposal", StringComparison.OrdinalIgnoreCase),
                        "Must not fabricate pending-proposal absence from timeout turn alone: " + rendered);
                }

                view.Meta.Turn = 299;
                string elapsed = EnginePanelInspector.FormatEmbassyAccess(view, rel, compact: false);
                Assert(!elapsed.Contains("Timeout", StringComparison.Ordinal) &&
                       !elapsed.Contains("Cooldown", StringComparison.Ordinal),
                    "Elapsed timeout must emit neither Timeout nor Cooldown: " + elapsed);
            });

            run("SR11-SocDiplo-2: Inline summary and exhaustion panel distinguish active, elapsed, and negative-sentinel TimeoutEndTurn", () =>
            {
                int unknownSentinel = 0 - 1;
                var view = BuildView(turn: 297, partner: 1, timeoutEndTurn: 299);
                view.LateWarTelemetry = new LateWarTelemetryDto
                {
                    ViewerEmpireIndex = 0,
                    Turn = 297,
                    SandboxFrame = 9100,
                    DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                    {
                        new() { OtherEmpireIndex = 1, TimeoutEndTurn = 299, NumberOfTurnsBeforeCanProposeAgain = 2, WarScoreGlobalMultiplierExact = 1m },
                        new() { OtherEmpireIndex = 2, TimeoutEndTurn = 296, NumberOfTurnsBeforeCanProposeAgain = 0, WarScoreGlobalMultiplierExact = 1m },
                        new() { OtherEmpireIndex = 3, TimeoutEndTurn = unknownSentinel, NumberOfTurnsBeforeCanProposeAgain = null, WarScoreGlobalMultiplierExact = 1m }
                    }
                };

                string inlineActive = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 1);
                string inlineElapsed = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 2);
                string inlineUnknown = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 3);

                Assert(inlineActive.Contains("TimeoutEndTurn=`299`", StringComparison.Ordinal) &&
                       inlineActive.Contains("[ProposalCooldownEnds: can propose again after this turn; not an expiring treaty]", StringComparison.Ordinal) &&
                       !inlineActive.Contains("(expired)", StringComparison.Ordinal),
                    "Inline active mismatch: " + inlineActive);
                Assert(inlineElapsed.Contains("TimeoutEndTurn=T296 (expired)", StringComparison.Ordinal) &&
                       inlineElapsed.Contains("[ProposalCooldownEnds: proposal cooldown elapsed; not an expiring treaty]", StringComparison.Ordinal),
                    "Inline elapsed mismatch: " + inlineElapsed);
                Assert(inlineUnknown.Contains("TimeoutEndTurn=`unknown`", StringComparison.Ordinal) &&
                       inlineUnknown.Contains("[ProposalCooldownEnds: proposal cooldown turn unknown; not an expiring treaty]", StringComparison.Ordinal) &&
                       !inlineUnknown.Contains("(expired)", StringComparison.Ordinal) &&
                       !inlineUnknown.Contains("T-1", StringComparison.Ordinal),
                    "Inline negative sentinel must stay unknown and not expired: " + inlineUnknown);

                var sbActive = new StringBuilder();
                var sbElapsed = new StringBuilder();
                var sbUnknown = new StringBuilder();
                LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbActive, view.LateWarTelemetry, 1);
                LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbElapsed, view.LateWarTelemetry, 2);
                LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbUnknown, view.LateWarTelemetry, 3);
                string panelActive = sbActive.ToString();
                string panelElapsed = sbElapsed.ToString();
                string panelUnknown = sbUnknown.ToString();

                Assert(panelActive.Contains("TimeoutEndTurn=`299` [ProposalCooldownEnds: can propose again after this turn; not an expiring treaty] [EmbassyProposalCooldown: target=E1; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer], TurnsBeforeCanProposeAgain=`2`", StringComparison.Ordinal),
                    "Panel active mismatch: " + panelActive);
                Assert(panelElapsed.Contains("TimeoutEndTurn=T296 (expired) [ProposalCooldownEnds: proposal cooldown elapsed; not an expiring treaty] [EmbassyProposalCooldown: target=E2; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer], TurnsBeforeCanProposeAgain=`0`", StringComparison.Ordinal),
                    "Panel elapsed mismatch: " + panelElapsed);
                Assert(panelUnknown.Contains("TimeoutEndTurn=`unknown` [ProposalCooldownEnds: proposal cooldown turn unknown; not an expiring treaty] [EmbassyProposalCooldown: target=E3; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer], OwnWarScoreGlobalMult=`1`", StringComparison.Ordinal) &&
                       !panelUnknown.Contains("TurnsBeforeCanProposeAgain", StringComparison.Ordinal) &&
                       !panelUnknown.Contains("(expired)", StringComparison.Ordinal) &&
                       !panelUnknown.Contains("T-1", StringComparison.Ordinal),
                    "Panel negative sentinel mismatch: " + panelUnknown);
            });

            run("SR11-SocDiplo-3: ProposalCooldownEnds adds zero extra backticks alongside CulturalProximity and keeps disagreeing UI count un-expired", () =>
            {
                var view = BuildView(turn: 297, partner: 1, timeoutEndTurn: 299);
                view.LateWarTelemetry = new LateWarTelemetryDto
                {
                    ViewerEmpireIndex = 0,
                    Turn = 297,
                    SandboxFrame = 9100,
                    DiplomaticExhaustionAndLogs = new List<BilateralWarExhaustionDto>
                    {
                        // TimeoutEndTurn <= Turn, yet native UI still reports 1 turn remaining -> must not label expired.
                        new() { OtherEmpireIndex = 1, TimeoutEndTurn = 296, NumberOfTurnsBeforeCanProposeAgain = 1, WarScoreGlobalMultiplierExact = 1m }
                    }
                };
                view.LateSocietyEconomy = new LateSocietyEconomyTelemetryDto
                {
                    ViewerEmpireIndex = 0,
                    CulturalProximity = new List<CulturalProximityDto>
                    {
                        new() { OtherEmpireIndex = 1, ProximityDefinitionName = "CulturalProximity_Close", ProximityValueExact = 0.75m }
                    }
                };

                string combined = LateTelemetryInlineSummaries.FormatDiplomacyLateSummary(view, 1);
                Assert(combined.Contains("TimeoutEndTurn=`296` [ProposalCooldownEnds: can propose again after this turn; not an expiring treaty] [EmbassyProposalCooldown: target=E1; native timer does not name proposal type (unknown/unlinked); respondable=false; not an incoming/pending offer]", StringComparison.Ordinal) &&
                       !combined.Contains("(expired)", StringComparison.Ordinal) &&
                       combined.Contains("CulturalProximity=`CulturalProximity_Close (0.75)`", StringComparison.Ordinal) &&
                       combined.Count(c => c == '`') == 8,
                    "Unexpected backtick or conflict-handling output: " + combined);

                var sbConflict = new StringBuilder();
                LateWarTelemetryPanels.AppendDiplomaticExhaustionAndLogs(sbConflict, view.LateWarTelemetry, 1);
                string panelConflict = sbConflict.ToString();
                Assert(panelConflict.Contains("TimeoutEndTurn=`296`", StringComparison.Ordinal) &&
                       !panelConflict.Contains("(expired)", StringComparison.Ordinal),
                    "Panel must not label TimeoutEndTurn expired when NumberOfTurnsBeforeCanProposeAgain > 0: " + panelConflict);
            });

            run("SR11-SocDiplo-4: SR-11 diplomacy files satisfy line-cap, pure-LF, no-BOM, secret-free, and strict purity", () =>
            {
                string root = FindRepoRoot();
                string[] allOwned =
                {
                    Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.Minor.cs"),
                    Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "LateTelemetryInlineSummaries.cs"),
                    Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "LateWarTelemetryPanels.cs"),
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR11SocDiploTests.cs")
                };
                string[] strictOwned =
                {
                    Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "LateTelemetryInlineSummaries.cs"),
                    Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "LateWarTelemetryPanels.cs"),
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR11SocDiploTests.cs")
                };
                string[] forbiddenTokens =
                {
                    "?? " + "0",
                    "= " + "-1",
                    "?? " + "int.MaxValue",
                    ".GetValueOrDefault" + "()",
                    "sk-" + "st-"
                };
                var silentCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);
                string secretPrefix = "sk-" + "st-";

                foreach (string path in allOwned)
                {
                    Assert(File.Exists(path), "Missing owned file: " + path);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), path + " must not have UTF-8 BOM.");
                    Assert(Array.IndexOf(raw, (byte)0x0D) < 0, path + " must use pure LF.");
                    string text = Utf8NoBom.GetString(raw);
                    int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
                    Assert(lines <= 1000, path + " exceeds 1,000 lines (" + lines + ").");
                    Assert(!text.Contains(secretPrefix, StringComparison.Ordinal), path + " contains forbidden secret prefix.");
                }
                foreach (string path in strictOwned)
                {
                    string text = File.ReadAllText(path, Utf8NoBom);
                    foreach (string tok in forbiddenTokens)
                    {
                        Assert(!text.Contains(tok, StringComparison.Ordinal), path + " contains forbidden token.");
                    }
                    Assert(!silentCatch.IsMatch(text), path + " contains silent empty catch block.");
                }
            });
        }

        private static EmpireCompleteHumanView BuildView(int turn, int partner, int timeoutEndTurn)
        {
            return new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0,
                    Turn = turn,
                    SandboxFrame = 9100,
                    NumberOfMajorEmpires = 4,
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
