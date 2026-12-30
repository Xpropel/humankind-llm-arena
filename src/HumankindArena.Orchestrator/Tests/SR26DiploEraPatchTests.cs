using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.Orchestrator.Tools;

namespace HumankindArena.Orchestrator
{
    /// <summary>
    /// SR-26 Diplomacy schema / bribe-label / DemandUnavailable closure suite (diplo-era-eng):
    /// - SR26-DiploEra-1 (SR25B FB#6): Pre-OpenGift diplomacy schema keeps edit/submit verbs gated while
    ///   explaining they unlock dynamically after OpenGift creates a draft; post-OpenGift exposes them.
    /// - SR26-DiploEra-2 (SR25A FB#1): Embassy BribeCosts keep DeepRound13B/C/D prefixes verbatim and
    ///   clarify they are CounterTreaty/CounterAgreement fee schedules, not standalone bribe verbs.
    /// - SR26-DiploEra-3 (SR25A_p1 FB#1): DemandUnavailable distinguishes cleared-since-turn-start demands
    ///   from still-present unreviewable rows and reports current CrisisStatus when available.
    /// - SR26-DiploEra-4: Line caps (incl. DemandResponses.cs &lt;= 400L), pure LF, 0 BOM, 0 secrets, 0 *.py.
    /// </summary>
    public static class SR26DiploEraPatchTests
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static void Register(Action<string, Action> run)
        {
            run("SR26-DiploEra-1 (SR25B FB#6): diplomacy action description explains post-OpenGift dynamic unlock", () =>
            {
                var v = BuildPeaceView(viewer: 0, peer: 1, turn: 358, frame: 900, crisisStatus: "None");
                var rel = v.Diplomacy.MajorRelations[0];
                rel.AvailableActions = new List<DiplomaticActionOptionDto>
                {
                    new() { Action = "StartToFillGiftProposition", IsAvailable = true, CanAfford = true, FailureFlags = "None" },
                    new() { Action = "ProposeGift", IsAvailable = true, CanAfford = true, FailureFlags = "None" }
                };
                var dipParams = MakeDipParams();
                DynamicActionSchemaPersonalizer.Enrich("diplomacy", dipParams, v);
                var preEnum = ReadEnum(dipParams);
                string preDesc = dipParams["properties"]!["action"]!["description"]!.GetValue<string>();
                Assert(preEnum.Contains("OpenGift") &&
                       !preEnum.Contains("SetGiftAmount") && !preEnum.Contains("SetGiftEntity") &&
                       !preEnum.Contains("CancelGift") && !preEnum.Contains("ProposeGift") &&
                       preDesc.Contains("16777.216", StringComparison.Ordinal) &&
                       preDesc.Contains("SetGiftAmount, SetGiftEntity, ProposeGift, CancelGift unlock dynamically into this enum after OpenGift creates a draft", StringComparison.Ordinal),
                    "Pre-OpenGift schema mismatch: enum=[" + string.Join(",", preEnum) + "] desc=" + preDesc);

                rel.GiftDraft = new OwnGiftDraftDto
                {
                    Sender = 0, Recipient = 1, Money = 100m, Influence = 0m,
                    CancelOnly = false, Review = "sr26-draft-review", Entities = new List<ulong>()
                };
                var postParams = MakeDipParams();
                DynamicActionSchemaPersonalizer.Enrich("diplomacy", postParams, v);
                var postEnum = ReadEnum(postParams);
                string postDesc = postParams["properties"]!["action"]!["description"]!.GetValue<string>();
                Assert(postEnum.Contains("SetGiftAmount") && postEnum.Contains("SetGiftEntity") &&
                       postEnum.Contains("CancelGift") && postEnum.Contains("ProposeGift") &&
                       !postDesc.Contains("after OpenGift creates a draft", StringComparison.Ordinal),
                    "Post-OpenGift schema must expose all gift edit/submit verbs: enum=[" + string.Join(",", postEnum) + "] desc=" + postDesc);
            });

            run("SR26-DiploEra-2 (SR25A FB#1): Embassy Bribes clarifies counter-offer fee schedule without breaking prefixes", () =>
            {
                var v = BuildPeaceView(viewer: 0, peer: 2, turn: 147, frame: 500, crisisStatus: "None");
                v.Diplomacy.ExpansionActive = false;
                var rel = v.Diplomacy.MajorRelations[0];
                rel.BribeCosts = new List<BribeCostDto>
                {
                    new() { CostKind = "TreatyType", Name = "EndCrisis", Index = 1, Cost = 0f, CostExact = 0m }
                };
                string panel = EnginePanelInspector.InspectPanel(v, "diplomacy", "2");
                Assert(panel.Contains("- **Embassy Bribe / Grievance Options** (check current proposals for payment terms): Bribes=[TreatyType:EndCrisis=0 Money]", StringComparison.Ordinal) &&
                       panel.Contains(" (counter-offer fees for CounterTreaty/CounterAgreement; no standalone bribe verb)", StringComparison.Ordinal),
                    "Diplomacy panel Bribes clarification mismatch:\n" + panel);
                string compact = V065FollowupRenderFacts.FormatDiplomacyEmbassyOptions(rel, verbose: false, v);
                Assert(compact.Contains("Bribes=[EndCrisis=0 Money] (counter-offer fees for CounterTreaty/CounterAgreement; no standalone bribe verb)", StringComparison.Ordinal),
                    "Compact Bribes clarification mismatch: " + compact);
            });

            run("SR26-DiploEra-3 (SR25A_p1 FB#1): DemandUnavailable distinguishes cleared vs unreviewable rows and reports CrisisStatus", () =>
            {
                // (a) Demand cleared since turn start -> empty Demands + CrisisStatus=None.
                var cleared = BuildPeaceView(viewer: 0, peer: 2, turn: 147, frame: 600, crisisStatus: "None");
                var (clearedErr, _) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                    "sr26-d1", "diplomacy", new() { ["empireId"] = "2", ["action"] = "StallForTime" }, cleared);
                Assert(clearedErr != null &&
                       clearedErr.StartsWith("ERROR [DemandUnavailable]: ", StringComparison.Ordinal) &&
                       clearedErr.Contains("No matching demand currently remains in the live snapshot", StringComparison.Ordinal) &&
                       clearedErr.Contains("CrisisStatus=None.", StringComparison.Ordinal) &&
                       clearedErr.Contains("Refresh diplomacy.", StringComparison.Ordinal),
                    "Cleared demand error mismatch: " + clearedErr);

                // (b) Directed row still present but fails DemandBundle.Review -> keeps unambiguous-terms message + CrisisStatus.
                var ambiguous = BuildPeaceView(viewer: 0, peer: 2, turn: 147, frame: 610, crisisStatus: "OnGoing");
                ambiguous.Diplomacy.Demands = new List<DemandDto>
                {
                    new()
                    {
                        Index = 546253132, InitiatorEmpireIndex = 2, TargetEmpireIndex = 0,
                        GrievanceType = "BorderFriction", Status = "Invalid",
                        TargetGainType = "Territory", TargetTerritoryIndex = 10, GrievanceCount = 1, TurnCreated = 146
                    }
                };
                var (ambErr, _) = SimulationOrderToolHandler.TranslateToBridgeCommand(
                    "sr26-d2", "diplomacy", new() { ["empireId"] = "2", ["action"] = "StallForTime" }, ambiguous);
                Assert(ambErr != null &&
                       ambErr.StartsWith("ERROR [DemandUnavailable]: ", StringComparison.Ordinal) &&
                       ambErr.Contains("No unambiguous active terms for this response.", StringComparison.Ordinal) &&
                       ambErr.Contains("CrisisStatus=OnGoing.", StringComparison.Ordinal) &&
                       ambErr.Contains("Refresh diplomacy.", StringComparison.Ordinal),
                    "Ambiguous demand error mismatch: " + ambErr);
            });

            run("SR26-DiploEra-4: Line caps, exact LF EOL, zero BOM, zero secrets, and zero Python files", () =>
            {
                string root = FindRepoRoot();
                var checks = new[]
                {
                    ("src/HumankindArena.Orchestrator/Tools/Catalog/DynamicActionSchemaPersonalizer.cs", 970),
                    ("src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.cs", 970),
                    ("src/HumankindArena.Orchestrator/Tools/Simulation/Translators/DiplomacyTranslator.cs", 400),
                    ("src/HumankindArena.CliHost/Panels/DemandResponses.cs", 400),
                    ("src/HumankindArena.Orchestrator/Tests/SR26DiploEraPatchTests.cs", 250)
                };
                string secretPrefix = "sk-" + "st-";
                foreach (var (relPath, maxLines) in checks)
                {
                    string full = Path.Combine(root, relPath.Replace('/', Path.DirectorySeparatorChar));
                    byte[] raw = File.ReadAllBytes(full);
                    Assert(!(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF),
                        $"{relPath} must have 0 BOM.");
                    string text = Utf8NoBom.GetString(raw);
                    Assert(!text.Contains('\r'), $"{relPath} must use pure LF EOL.");
                    Assert(!text.Contains(secretPrefix, StringComparison.Ordinal), $"{relPath} contains forbidden secret prefix.");
                    int lines = text.Split('\n').Length - (text.EndsWith('\n') ? 1 : 0);
                    Assert(lines <= maxLines, $"{relPath} has {lines} lines (cap {maxLines}).");
                }
                Assert(Directory.EnumerateFiles(root, "*.py", SearchOption.AllDirectories)
                    .All(p => p.Contains(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
                    "Zero *.py files permitted in repo.");
            });
        }

        private static JsonObject MakeDipParams() => new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["empireId"] = new JsonObject { ["type"] = "integer" },
                ["action"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray("ProposeAllianceTreaty"), ["description"] = "static" }
            }
        };

        private static HashSet<string> ReadEnum(JsonObject dipParams) =>
            (dipParams["properties"]!["action"]!["enum"] as JsonArray)!
                .Select(n => n!.GetValue<string>())
                .ToHashSet(StringComparer.Ordinal);

        private static EmpireCompleteHumanView BuildPeaceView(int viewer, int peer, int turn, int frame, string crisisStatus) => new()
        {
            Meta = new TurnMetaAndVictoryState
            {
                BridgeVersion = "0.6.20", GameId = "sr26-g", LoadId = "sr26-l", EmpireIndex = viewer,
                Turn = turn, SandboxFrame = frame, NumberOfMajorEmpires = 4, IsAlive = true,
                KnownFameStandings = new List<FameStandingDto>
                {
                    new() { EmpireIndex = viewer, IsSelf = true, IsAlive = true },
                    new() { EmpireIndex = peer, IsAlive = true }
                }
            },
            Economy = new EconomyAndResourcesState { MoneyStock = 1000f, MoneyStockExact = 1000m, InfluenceStock = 500f, InfluenceStockExact = 500m },
            Diplomacy = new DiplomacyCompleteState
            {
                GrievanceViewerEmpireIndex = viewer,
                MajorRelations = new List<MajorDiplomaticRelationDto>
                {
                    new()
                    {
                        OtherEmpireIndex = peer, OtherEmpireName = $"Peer{peer}", IsFullyKnown = true, OtherIsAlive = true,
                        IsAtWar = false, DiplomaticState = "Peace",
                        Conflict = new EmbassyConflictDto
                        {
                            ViewerEmpireIndex = viewer, PartnerEmpireIndex = peer,
                            CrisisStatus = crisisStatus, DemandSourcesRead = true
                        },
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
