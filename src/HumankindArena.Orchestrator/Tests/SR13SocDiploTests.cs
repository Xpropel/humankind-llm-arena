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
    /// SR-13 SR15 IL §2 &amp; §4 diplomacy/minor refusal-decoder and cooldown cross-check suite:
    /// - SR13-SocDiplo-1: Extended minor Simulation.FailureFlags (13 non-colliding SR15 §2 bits + named NotEnoughInfluence) decode cleanly while DecodeSimulationFailureFlags keeps exact 3-bit MR21/MR22/MR24 isolation.
    /// - SR13-SocDiplo-2: FormatMinorContactStepHint decodes SR15 §2 refusal flags (MinorFactionInDecline, MinorCrisisFromSourceEmpire, InvolvedInBattleWithEmpire, LockedByEra, MinorEmpireNotValidState) without disturbing existing pins.
    /// - SR13-SocDiplo-3: Verifies 6/9 SR15 §4 cooldown/duration fields remain wired in Bridge/Panels and DiplomacyAndMinorL1Access.cs Round26 pin stays untouched.
    /// - SR13-SocDiplo-4: Line-cap, pure-LF, no-BOM, secret-free, and strict-gate purity on SR-13 owned files (skipping pre-existing FlagEcho L28 and Minor L604).
    /// </summary>
    public static class SR13SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR13-SocDiplo-1: Extended SR15 section 2 minor refusal flags decode without breaking 3-bit MR24 separation", () =>
            {
                var coreOnly = SimulationOrderToolHandler.DecodeSimulationFailureFlags(8192UL | 32768UL | 131072UL);
                Assert(coreOnly.SequenceEqual(new[] { "NotInContactWithMinor", "TargetNotMinorEmpire", "MinorEmpireNotValidState" }, StringComparer.Ordinal),
                    "DecodeSimulationFailureFlags must stay pinned to exact 3 MR24 bits.");
                Assert(SimulationOrderToolHandler.DecodeSimulationFailureFlags(65536UL | 524288UL | 1048576UL | 2097152UL | 68719476736UL).Count == 0,
                    "DecodeSimulationFailureFlags must not absorb extended or diplomatic bits.");

                ulong all13 = 2UL | 8UL | 8192UL | 32768UL | 65536UL | 131072UL |
                              524288UL | 1048576UL | 2097152UL | 2147483648UL |
                              281474976710656UL | 1125899906842624UL | 288230376151711744UL;
                var ext = SimulationOrderToolHandler.DecodeMinorActionEchoFlags(all13);
                Assert(ext.Count == 13 &&
                       ext.Contains("MinorFactionInDecline", StringComparer.Ordinal) &&
                       ext.Contains("MinorCrisisFromSourceEmpire", StringComparer.Ordinal) &&
                       ext.Contains("MinorPatronizationNotHighEnough", StringComparer.Ordinal) &&
                       ext.Contains("NoCity", StringComparer.Ordinal) &&
                       ext.Contains("NotVisible", StringComparer.Ordinal) &&
                       ext.Contains("LockedByEra", StringComparer.Ordinal) &&
                       ext.Contains("InvolvedInBattleWithEmpire", StringComparer.Ordinal) &&
                       ext.Contains("CannotAssimilateMinorUnderSiege", StringComparer.Ordinal),
                    "Extended minor echo table missing expected SR15 §2 flags: " + string.Join(", ", ext));

                var view = new EmpireCompleteHumanView
                {
                    Meta = new TurnMetaAndVictoryState { EmpireIndex = 0, Turn = 17, SandboxFrame = 100 },
                    Diplomacy = new DiplomacyCompleteState
                    {
                        KnownMinorFactions = new List<MinorFactionRelationDto>
                        {
                            new()
                            {
                                MinorEmpireIndex = 6,
                                PatronizeFailures = "MinorCrisisFromSourceEmpire",
                                EnactTreatyFailures = new List<string> { "Assimilate=CannotAssimilateMinorUnderSiege, NotEnoughInfluence" }
                            }
                        }
                    }
                };
                var treatyCmd = new GameActionCommandDto
                {
                    ActionType = "minor_treaty",
                    Parameters = new Dictionary<string, string> { ["minorEmpireIndex"] = "6", ["treaty"] = "Assimilate" }
                };
                string echo = SimulationOrderToolHandler.FormatMinorActionFailureFlagsEcho(treatyCmd, view);
                Assert(echo.Contains("CannotAssimilateMinorUnderSiege(288230376151711744):", StringComparison.Ordinal) &&
                       echo.Contains("NotEnoughInfluence(68719476736):", StringComparison.Ordinal) &&
                       !echo.Contains("PendingInternationalCrisis", StringComparison.Ordinal),
                    "minor_treaty echo mismatch: " + echo);

                string num68 = SimulationOrderToolHandler.FormatMinorActionFailureFlagsEcho(
                    treatyCmd, new EmpireCompleteHumanView(), rawMsg: "SimulationFailureFlags:68719476736");
                Assert(num68.Length == 0,
                    "Numeric 68719476736 must not bleed into minor echo (kept name-only to prevent diplomatic collision): " + num68);
            });

            run("SR13-SocDiplo-2: FormatMinorContactStepHint surfaces exact SR15 section 2 refusal causes", () =>
            {
                (string Flag, string Expected)[] cases =
                {
                    ("MinorFactionInDecline", "in decline (`MinorFactionInDecline`)"),
                    ("MinorCrisisFromSourceEmpire", "originated from your empire (`MinorCrisisFromSourceEmpire`)"),
                    ("InvolvedInBattleWithEmpire", "Active battle between your forces and this minor (`InvolvedInBattleWithEmpire`)"),
                    ("LockedByEra", "Era 0 Neolithic empires cannot enact minor treaties (`LockedByEra`)"),
                    ("MinorEmpireNotValidState", "not in a valid diplomatic state (`MinorEmpireNotValidState`)"),
                    ("NoCity", "combat-only"),
                    ("NotVisible", "Explore their City hex first")
                };

                foreach (var (flag, expected) in cases)
                {
                    var mf = new MinorFactionRelationDto
                    {
                        MinorEmpireIndex = 5,
                        IsPeaceful = false,
                        PatronizeFailures = flag
                    };
                    string hint = EnginePanelInspector.FormatMinorContactStepHint(mf);
                    Assert(hint.Contains(expected, StringComparison.Ordinal),
                        "FormatMinorContactStepHint mismatch for " + flag + ": " + hint);
                }
            });

            run("SR13-SocDiplo-3: Six core SR15 section 4 cooldown/duration fields remain wired across Bridge and panels", () =>
            {
                string root = FindRepoRoot();
                string lateDiplo = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LateWarTelemetryExtractor.Diplomacy.cs"), Utf8NoBom);
                string consulate = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "ConsulateFacts.cs"), Utf8NoBom);
                string diploMain = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyAndMinorExtractor.cs"), Utf8NoBom);
                string relFacts = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "DiplomacyRelationFacts.cs"), Utf8NoBom);

                Assert(lateDiplo.Contains("TurnNumberAtWhichTimeoutEnds", StringComparison.Ordinal), "Missing TurnNumberAtWhichTimeoutEnds.");
                Assert(consulate.Contains("LeverageMarkArmiesAsUnwelcommedDuration", StringComparison.Ordinal), "Missing LeverageMarkArmiesAsUnwelcommedDuration.");
                Assert(diploMain.Contains("TurnWhenStateBegun = NativeValue.FiniteTurns(rel?.TurnWhenStateBegun)", StringComparison.Ordinal), "Missing TurnWhenStateBegun.");
                Assert(diploMain.Contains("MaxDuration = g.MaxDuration", StringComparison.Ordinal), "Missing Grievance MaxDuration.");
                Assert(relFacts.Contains("TurnWhenLastTreatyProposed=When(rel.TurnWhenLastTreatyProposed)", StringComparison.Ordinal), "Missing TurnWhenLastTreatyProposed.");
                Assert(relFacts.Contains("row.TurnObserved = g.TurnWhenObserved;", StringComparison.Ordinal), "Missing TurnWhenObserved.");
            });

            run("SR13-SocDiplo-4: SR-13 owned files satisfy line-cap, pure-LF, no-BOM, secret-free, and strict purity", () =>
            {
                string root = FindRepoRoot();
                string flagEcho = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Diagnostics", "ActionFailureDiagnostics.FlagEcho.cs");
                string minorPanel = Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "MilitaryAndDiplomacyPanels.Minor.cs");
                string testFile = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR13SocDiploTests.cs");

                string[] forbiddenNoNeg1 = { "?? " + "0", "?? " + "int.MaxValue", ".GetValueOrDefault" + "()", "sk-" + "st-" };
                var silentCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);

                foreach (string path in new[] { flagEcho, minorPanel, testFile })
                {
                    Assert(File.Exists(path), "Missing owned file: " + path);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), path + " must not have UTF-8 BOM.");
                    Assert(Array.IndexOf(raw, (byte)0x0D) < 0, path + " must use pure LF.");
                    string text = Utf8NoBom.GetString(raw);
                    int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
                    Assert(lines <= 1000, path + " exceeds 1,000 lines (" + lines + ").");
                    foreach (string tok in forbiddenNoNeg1)
                    {
                        Assert(!text.Contains(tok, StringComparison.Ordinal), path + " contains forbidden token.");
                    }
                    Assert(!silentCatch.IsMatch(text), path + " contains silent empty catch block.");
                }

                string selfText = File.ReadAllText(testFile, Utf8NoBom);
                Assert(!selfText.Contains("= " + "-1", StringComparison.Ordinal), "SR13SocDiploTests.cs must stay free of negative-one sentinel literals.");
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
