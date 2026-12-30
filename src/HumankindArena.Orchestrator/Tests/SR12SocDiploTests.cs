using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-12 diplomacy field-coverage audit, live-filtered tool contract, and SR14 §5 surrender verification suite:
    /// - SR12-SocDiplo-1: DiplomacyAndSocietyToolDefs documents live-filtered/DLC6 gating across all 5 diplomacy tools while preserving DiplomacySchemaActions() pins; DiplomacyActionCanonicalizer.AvailableSuffix() directs callers to live AvailableActions.
    /// - SR12-SocDiplo-2: Exposure-blocked Diplomacy LegacyProjection fields stay unassigned in HumankindLLMBridge while live-reachable Congress/Consulate/Proposition fields remain wired.
    /// - SR12-SocDiplo-3: LiveSurrender.cs preserves SR14 §5 native fields and R14 null recomputation guards; SimulationOrderToolHandler.cs records paired action_views/ stages.
    /// - SR12-SocDiplo-4: Line-cap, BOM, EOL preservation, secret-free, and strict-gate purity checks on SR-12 owned files.
    /// </summary>
    public static class SR12SocDiploTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR12-SocDiplo-1: Diplomacy tool defs and canonicalizer point callers to live-filtered native actions", () =>
            {
                string root = FindRepoRoot();
                string defsPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "DiplomacyAndSocietyToolDefs.cs");
                string defs = File.ReadAllText(defsPath, Utf8NoBom);

                Assert(defs.Contains("DiplomacyActionCanonicalizer.CanonicalActions", StringComparison.Ordinal) &&
                       defs.Contains("Live-filtered DiplomaticAction.", StringComparison.Ordinal) &&
                       defs.Contains("Live-filtered action (narrowed per snapshot from native grievances).", StringComparison.Ordinal) &&
                       defs.Contains("Live-filtered op from active war/draft state: propose|force|accept|refuse|cancel|allow_ally.", StringComparison.Ordinal) &&
                       defs.Contains("Live-filtered DLC6 op: agreement|leverage|demilitarize (unavailable when ExpansionActive!=true).", StringComparison.Ordinal) &&
                       defs.Contains("Live-filtered DLC6 op: vote_civic|bribe_civic|vote_crisis|bribe_crisis|contribute_consensus|start_civic_vote (cleared when ExpansionActive!=true).", StringComparison.Ordinal) &&
                       defs.Contains("Live-filtered crisis side (vote_crisis).", StringComparison.Ordinal),
                    "Diplomacy tool definitions must mark all 5 diplomacy tools as live-filtered / DLC6-gated while retaining static catalog baseline.");

                string suffix = DiplomacyActionCanonicalizer.AvailableSuffix();
                Assert(suffix.Contains("live-filtered `diplomacy.action` enum", StringComparison.Ordinal) &&
                       suffix.Contains("native AvailableActions", StringComparison.Ordinal) &&
                       !suffix.Contains("canonical engine `DiplomaticAction` names listed in the `diplomacy.action` schema enum", StringComparison.Ordinal),
                    "AvailableSuffix must point to live AvailableActions, got: " + suffix);

                var rejected = DiplomacyActionCanonicalizer.Resolve("NonExistentAction");
                Assert(rejected.Route == DiplomacyActionCanonicalizer.Route.Rejected &&
                       rejected.Error.Contains("native AvailableActions", StringComparison.Ordinal),
                    "Rejected diplomacy action error must guide callers to live AvailableActions: " + rejected.Error);
            });

            run("SR12-SocDiplo-2: LegacyProjection Diplomacy fields remain unassigned in Bridge while live-reachable vote/consulate fields stay wired", () =>
            {
                string root = FindRepoRoot();
                string bridgeDir = Path.Combine(root, "src", "HumankindLLMBridge");
                string allBridge = string.Join("\n",
                    Directory.EnumerateFiles(bridgeDir, "*.cs", SearchOption.AllDirectories)
                        .Where(p => !IsBuildArtifactPath(p))
                        .Select(p => File.ReadAllText(p, Utf8NoBom)));

                string[] forbiddenBridgeAssignments =
                {
                    "WarScoreCost", "WarScoreCostExact", "MoneyAmount",
                    "MoneyMax", "MoneyMaxExact", "InfluenceMax", "InfluenceMaxExact",
                    "CooldownRemainingTurns", "CrisisId", "DeclarationAffordable",
                    "DeclarationFlags", "IncomingPayment", "TradeResourcesSummary", "ReceivedCount"
                };
                foreach (string field in forbiddenBridgeAssignments)
                {
                    var rx = new Regex(@"\b" + Regex.Escape(field) + @"\s*=", RegexOptions.Compiled);
                    Assert(!rx.IsMatch(allBridge),
                        "LegacyProjection field '" + field + "' must never be assigned in HumankindLLMBridge.");
                }

                string congress = File.ReadAllText(Path.Combine(bridgeDir, "Extractors", "CongressFacts.cs"), Utf8NoBom);
                Assert(congress.Contains("tally.VoterCount++", StringComparison.Ordinal) &&
                       congress.Contains("tally.KnownVoterEmpireIndices.Add(", StringComparison.Ordinal) &&
                       congress.Contains("dto.KnownBallots.Add(", StringComparison.Ordinal) &&
                       congress.Contains("dto.ChoiceTallies.Add(", StringComparison.Ordinal) &&
                       congress.Contains("dto.SideTallies.Add(", StringComparison.Ordinal) &&
                       congress.Contains("AppendCrisisDemandSummaries(", StringComparison.Ordinal),
                    "CongressFacts.cs lost live ballot/tally/demand-summary extraction.");

                string consulate = File.ReadAllText(Path.Combine(bridgeDir, "Extractors", "ConsulateFacts.cs"), Utf8NoBom);
                Assert(consulate.Contains("result.TerritoryFlags[", StringComparison.Ordinal),
                    "ConsulateFacts.cs lost DemilitarizationState.TerritoryFlags extraction.");

                string props = File.ReadAllText(Path.Combine(bridgeDir, "Extractors", "DiplomacyAndMinorExtractor.Propositions.cs"), Utf8NoBom);
                Assert(props.Contains("LivePropositionsL1.TryRead(", StringComparison.Ordinal) &&
                       props.Contains("relDto.PendingAgreementProposition = new DiplomaticPropositionDto", StringComparison.Ordinal) &&
                       props.Contains("relDto.PendingTreatyPropositions.Add(new PendingTreatyPropositionDto", StringComparison.Ordinal),
                    "DiplomacyAndMinorExtractor.Propositions.cs lost live L1 proposition extraction.");
            });

            run("SR12-SocDiplo-3: LiveSurrender preserves SR14 section 5 fields and R14 null guards; order handler records paired action_views", () =>
            {
                string root = FindRepoRoot();
                string surrender = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "LiveSurrender.cs"), Utf8NoBom);
                foreach (string field in new[]
                {
                    "WinnerWarScoreExact", "OverallDemandCostExact", "IncludedDemandCostExact",
                    "IncludedTerritoriesCostExact", "MoneyRetributionIncluded", "SubmissionIncluded",
                    "IsForced", "EmpireToFill", "ProposedAtTurn", "DemandGainType",
                    "WarCostPerGrievanceExact", "NumberOfGrievances",
                    "spDto.TotalIncludedWarCostExact = null;",
                    "spDto.RemainingWarScoreExact = null;",
                    "spDto.BetterPropositionPossible = null;"
                })
                {
                    Assert(surrender.Contains(field, StringComparison.Ordinal),
                        "LiveSurrender.cs missing expected SR14/R14 field or guard: " + field);
                }

                string handler = File.ReadAllText(
                    Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "SimulationOrderToolHandler.cs"),
                    Utf8NoBom);
                foreach (string stage in new[] { "\"pre_action\"", "\"post_pending\"", "\"post_reject\"", "\"post_accept\"" })
                {
                    Assert(handler.Contains("RecordActionView(", StringComparison.Ordinal) &&
                           handler.Contains(stage, StringComparison.Ordinal),
                        "SimulationOrderToolHandler.cs missing paired action_views stage: " + stage);
                }
            });

            run("SR12-SocDiplo-4: SR-12 diplomacy files satisfy line-cap, BOM, secret-free, and strict purity", () =>
            {
                string root = FindRepoRoot();
                string defsPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Catalog", "DiplomacyAndSocietyToolDefs.cs");
                string canonPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tools", "Simulation", "Translators", "DiplomacyActionCanonicalizer.cs");
                string testPath = Path.Combine(root, "src", "HumankindArena.Orchestrator", "Tests", "SR12SocDiploTests.cs");

                string[] forbiddenTokens =
                {
                    "?? " + "0",
                    "= " + "-1",
                    "?? " + "int.MaxValue",
                    ".GetValueOrDefault" + "()",
                    "sk-" + "st-"
                };
                var silentCatch = new Regex(@"catch\s*(?:\([^)]*\))?\s*\{\s*\}", RegexOptions.Compiled);

                foreach (string path in new[] { defsPath, canonPath, testPath })
                {
                    Assert(File.Exists(path), "Missing owned file: " + path);
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF), path + " must not have UTF-8 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    int lines = text.Length == 0 ? 0 : text.Count(c => c == '\n') + (text.EndsWith("\n", StringComparison.Ordinal) ? 0 : 1);
                    Assert(lines <= 1000, path + " exceeds 1,000 lines (" + lines + ").");
                    foreach (string tok in forbiddenTokens)
                    {
                        Assert(!text.Contains(tok, StringComparison.Ordinal), path + " contains forbidden token.");
                    }
                    Assert(!silentCatch.IsMatch(text), path + " contains silent empty catch block.");
                }

                // Pure LF on LF-owned files.
                foreach (string path in new[] { canonPath, testPath })
                {
                    byte[] raw = File.ReadAllBytes(path);
                    Assert(Array.IndexOf(raw, (byte)0x0D) < 0, path + " must use pure LF.");
                }
            });
        }

        private static bool IsBuildArtifactPath(string path)
        {
            string norm = path.Replace('\\', '/');
            return norm.Contains("/bin/", StringComparison.OrdinalIgnoreCase) ||
                   norm.Contains("/obj/", StringComparison.OrdinalIgnoreCase);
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
