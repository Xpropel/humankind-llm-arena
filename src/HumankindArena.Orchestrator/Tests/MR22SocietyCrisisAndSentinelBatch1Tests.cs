using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-22 Alpha verification suite:
/// 1) [NativeSentinel] Batch #1 across 11 Society/Diplomacy/Congress Contracts files (55 properties):
///    every non-nullable '= -1;' property carries [NativeSentinel("...")] with non-empty meaning in both
///    source and compiled assembly metadata.
/// 2) OrderStartCrisisVote has 0 non-test constructors anywhere under src/, while OrderDiplomaticAction
///    remains the human path for DeclareInternationalCrisis.
/// 3) VoteBinding.cs and DiplomacyAndCongressOrders.cs strictly block start_crisis_vote (citing NativeOrders17.md:9),
///    VoteBinding.Select rejects both vote_congress/start_crisis_vote and start_crisis_vote even when a row is present,
///    and SandboxOrderDiagnostics.SocietyAndProgression.cs keeps ReligionFailureFlags distinct from EmpireMiscFlags.
/// 4) net472 C# 7.3 hygiene, LF/CRLF preservation, balanced delimiters, and <= 1,000L across all 14 edited files.
/// </summary>
public static class MR22SocietyCrisisAndSentinelBatch1Tests
{
    private static readonly string[] Batch1ContractsFiles =
    {
        "src/HumankindArena.Contracts/AffinityChoices.cs",
        "src/HumankindArena.Contracts/CongressRules.cs",
        "src/HumankindArena.Contracts/CongressVoteModels.cs",
        "src/HumankindArena.Contracts/ConsulateChoice.cs",
        "src/HumankindArena.Contracts/DemandBundle.cs",
        "src/HumankindArena.Contracts/DiplomacyAndEspionageModels.cs",
        "src/HumankindArena.Contracts/DiplomacyExtendedParityModels.cs",
        "src/HumankindArena.Contracts/DiplomacyGraphAndActionModels.cs",
        "src/HumankindArena.Contracts/DiplomacyLeverageModels.cs",
        "src/HumankindArena.Contracts/ReligionTenetModels.cs",
        "src/HumankindArena.Contracts/WonderPlacementPreviewModels.cs"
    };

    private static readonly string[] Task2Files =
    {
        "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs",
        "src/PlayerScope/BridgeGuard/VoteBinding.cs",
        "src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs"
    };

    private static readonly (Type DeclaringType, string PropertyName)[] ExpectedSentinelProps =
    {
        // AffinityChoices.cs (3)
        (typeof(AffinityChoiceSet), nameof(AffinityChoiceSet.ViewerEmpireIndex)),
        (typeof(AffinityChoiceSet), nameof(AffinityChoiceSet.Turn)),
        (typeof(AffinityChoiceSet), nameof(AffinityChoiceSet.SandboxFrame)),
        // CongressRules.cs (3)
        (typeof(CongressOptionDto), nameof(CongressOptionDto.ViewerEmpireIndex)),
        (typeof(CongressOptionDto), nameof(CongressOptionDto.Choice)),
        (typeof(CongressOptionDto), nameof(CongressOptionDto.EmpireIndex)),
        // CongressVoteModels.cs (3)
        (typeof(CongressBallotTallyDto), nameof(CongressBallotTallyDto.ChoiceIndex)),
        (typeof(CongressKnownBallotDto), nameof(CongressKnownBallotDto.EmpireIndex)),
        (typeof(CongressKnownBallotDto), nameof(CongressKnownBallotDto.ChoiceIndex)),
        // ConsulateChoice.cs (5)
        (typeof(ConsulateOption), nameof(ConsulateOption.Viewer)),
        (typeof(ConsulateOption), nameof(ConsulateOption.Peer)),
        (typeof(ConsulateOption), nameof(ConsulateOption.Turn)),
        (typeof(DemilitarizationState), nameof(DemilitarizationState.Viewer)),
        (typeof(DemilitarizationState), nameof(DemilitarizationState.Turn)),
        // DemandBundle.cs (2)
        (typeof(DemandPaymentDto), nameof(DemandPaymentDto.ViewerEmpireIndex)),
        (typeof(DemandPaymentDto), nameof(DemandPaymentDto.ClaimantEmpireIndex)),
        // DiplomacyAndEspionageModels.cs (27)
        (typeof(EmbassyConflictDto), nameof(EmbassyConflictDto.ViewerEmpireIndex)),
        (typeof(EmbassyConflictDto), nameof(EmbassyConflictDto.PartnerEmpireIndex)),
        (typeof(PendingTreatyPropositionDto), nameof(PendingTreatyPropositionDto.InitiatorEmpireIndex)),
        (typeof(PendingTreatyPropositionDto), nameof(PendingTreatyPropositionDto.SignerEmpireIndex)),
        (typeof(ViewerTradeNetworkDto), nameof(ViewerTradeNetworkDto.ViewerEmpireIndex)),
        (typeof(TradeTerritoryDto), nameof(TradeTerritoryDto.TerritoryIndex)),
        (typeof(TradeTerritoryDto), nameof(TradeTerritoryDto.Imports)),
        (typeof(TradeTerritoryDto), nameof(TradeTerritoryDto.Exports)),
        (typeof(ConsulateAgreementDto), nameof(ConsulateAgreementDto.InitiatorEmpireIndex)),
        (typeof(ConsulatePropositionDto), nameof(ConsulatePropositionDto.InitiatorEmpireIndex)),
        (typeof(ConsulatePropositionDto), nameof(ConsulatePropositionDto.SignerEmpireIndex)),
        (typeof(DiplomaticPropositionDto), nameof(DiplomaticPropositionDto.InitiatorEmpireIndex)),
        (typeof(DiplomaticPropositionDto), nameof(DiplomaticPropositionDto.SignerEmpireIndex)),
        (typeof(DiplomaticPropositionDto), nameof(DiplomaticPropositionDto.TurnProposed)),
        (typeof(GrievanceDto), nameof(GrievanceDto.LinkedDemandIndex)),
        (typeof(GrievanceDto), nameof(GrievanceDto.TargetTerritoryIndex)),
        (typeof(DemandDto), nameof(DemandDto.TargetTerritoryIndex)),
        (typeof(DemandDto), nameof(DemandDto.GrievanceCount)),
        (typeof(EmbassyAccessDto), nameof(EmbassyAccessDto.ViewerEmpireIndex)),
        (typeof(EmbassyAccessDto), nameof(EmbassyAccessDto.PartnerEmpireIndex)),
        (typeof(EmbassyAccessDto), nameof(EmbassyAccessDto.ProposalTimeoutEndTurn)),
        (typeof(MinorPatronageGroupDto), nameof(MinorPatronageGroupDto.Level)),
        (typeof(InternationalCivicVoteDto), nameof(InternationalCivicVoteDto.SessionLeaderEmpireIndex)),
        (typeof(InternationalCivicVoteDto), nameof(InternationalCivicVoteDto.MyChoiceIndex)),
        (typeof(InternationalCrisisVoteDto), nameof(InternationalCrisisVoteDto.DeclaratorEmpireIndex)),
        (typeof(InternationalCrisisVoteDto), nameof(InternationalCrisisVoteDto.TargetedEmpireIndex)),
        (typeof(InternationalCrisisVoteDto), nameof(InternationalCrisisVoteDto.MySidedEmpireIndex)),
        // DiplomacyExtendedParityModels.cs (4)
        (typeof(MinorPatronRankDto), nameof(MinorPatronRankDto.Rank)),
        (typeof(MinorPatronRankDto), nameof(MinorPatronRankDto.EmpireIndex)),
        (typeof(SharedUnitsPreviewDto), nameof(SharedUnitsPreviewDto.ViewerEmpireIndex)),
        (typeof(SharedUnitsPreviewDto), nameof(SharedUnitsPreviewDto.OtherEmpireIndex)),
        // DiplomacyGraphAndActionModels.cs (2)
        (typeof(ThirdPartyRelationDto), nameof(ThirdPartyRelationDto.ThirdPartyEmpireIndex)),
        (typeof(KnownOccupiedCityDto), nameof(KnownOccupiedCityDto.TerritoryIndex)),
        // DiplomacyLeverageModels.cs (4)
        (typeof(LeverageActionDto), nameof(LeverageActionDto.LastUsedTurn)),
        (typeof(BribeCostDto), nameof(BribeCostDto.Index)),
        (typeof(GrievanceOpportunityDto), nameof(GrievanceOpportunityDto.GrievanceIndex)),
        (typeof(GrievanceOpportunityDto), nameof(GrievanceOpportunityDto.TurnObserved)),
        // ReligionTenetModels.cs (1)
        (typeof(TenetTierInfoDto), nameof(TenetTierInfoDto.TierIndex)),
        // WonderPlacementPreviewModels.cs (1)
        (typeof(WonderPlacementPreviewDto), nameof(WonderPlacementPreviewDto.EmpireIndex))
    };

    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR22-Alpha assertion failed: " + message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    File.Exists(Path.Combine(dir.FullName, "docs", "FallbackAuditAllowlist.json")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repo root.");
        }

        static string ReadRepo(string root, string rel) =>
            File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

        static string StripCommentsAndStrings(string source) =>
            Regex.Replace(
                source,
                @"//[^\r\n]*|/\*.*?\*/|@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'",
                string.Empty,
                RegexOptions.Singleline);

        run("MR22-Alpha-1: All 55 Batch #1 Contracts '= -1;' properties carry [NativeSentinel] with non-empty meaning", () =>
        {
            string root = FindRepoRoot();
            Assert(Batch1ContractsFiles.Length == 11, "Batch #1 must span exactly 11 Contracts files.");
            Assert(ExpectedSentinelProps.Length == 55, "ExpectedSentinelProps must contain exactly 55 entries.");

            var attrRx = new Regex(@"^\s*\[NativeSentinel\(""([^""]+)""\)\]\s*$");
            int sourceCount = 0;
            foreach (string rel in Batch1ContractsFiles)
            {
                string[] lines = File.ReadAllLines(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!Regex.IsMatch(lines[i], @"=\s*-1\s*;")) continue;
                    sourceCount++;
                    Assert(i > 0, $"Missing [NativeSentinel] above line {i + 1} in {rel}.");
                    Match m = attrRx.Match(lines[i - 1]);
                    Assert(m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value),
                        $"Invalid or empty [NativeSentinel] above line {i + 1} in {rel}: {lines[i - 1]}");
                }
            }
            Assert(sourceCount == 55, $"Expected 55 '= -1;' properties in Batch #1 source scan, found {sourceCount}.");

            static void AssertSemanticMeaning(string key, string propName, string meaning)
            {
                string m = meaning.ToLowerInvariant();
                if (propName == "SandboxFrame")
                {
                    Assert(m.Contains("sandbox frame", StringComparison.Ordinal) &&
                           !m.Contains("turn", StringComparison.Ordinal) &&
                           !m.Contains("empire index", StringComparison.Ordinal),
                        $"Misaligned SandboxFrame meaning on {key}: {meaning}");
                    return;
                }
                if (propName.Contains("Turn", StringComparison.Ordinal))
                {
                    Assert(m.Contains("turn", StringComparison.Ordinal) &&
                           !m.Contains("empire index", StringComparison.Ordinal) &&
                           !m.Contains("sandbox frame", StringComparison.Ordinal) &&
                           !m.Contains("rank", StringComparison.Ordinal),
                        $"Misaligned Turn meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "Choice" || propName.Contains("ChoiceIndex", StringComparison.Ordinal))
                {
                    Assert(m.Contains("choice", StringComparison.Ordinal) &&
                           !m.Contains("empire index", StringComparison.Ordinal) &&
                           !m.Contains("turn", StringComparison.Ordinal) &&
                           !m.Contains("rank", StringComparison.Ordinal),
                        $"Misaligned Choice meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "Rank")
                {
                    Assert(m.Contains("rank", StringComparison.Ordinal) &&
                           !m.Contains("empire index", StringComparison.Ordinal) &&
                           !m.Contains("turn", StringComparison.Ordinal),
                        $"Misaligned Rank meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "Level")
                {
                    Assert(m.Contains("level", StringComparison.Ordinal) &&
                           !m.Contains("empire index", StringComparison.Ordinal),
                        $"Misaligned Level meaning on {key}: {meaning}");
                    return;
                }
                if (propName.Contains("TerritoryIndex", StringComparison.Ordinal))
                {
                    Assert(m.Contains("territory", StringComparison.Ordinal) &&
                           !m.Contains("empire index", StringComparison.Ordinal),
                        $"Misaligned TerritoryIndex meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "Imports" || propName == "Exports")
                {
                    Assert(m.Contains("trade flow", StringComparison.Ordinal) &&
                           !m.Contains("empire index", StringComparison.Ordinal),
                        $"Misaligned trade flow meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "LinkedDemandIndex")
                {
                    Assert(m.Contains("demand", StringComparison.Ordinal) && !m.Contains("empire index", StringComparison.Ordinal),
                        $"Misaligned LinkedDemandIndex meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "GrievanceCount")
                {
                    Assert(m.Contains("grievance count", StringComparison.Ordinal) && !m.Contains("empire index", StringComparison.Ordinal),
                        $"Misaligned GrievanceCount meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "GrievanceIndex")
                {
                    Assert(m.Contains("grievance index", StringComparison.Ordinal) && !m.Contains("empire index", StringComparison.Ordinal),
                        $"Misaligned GrievanceIndex meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "TierIndex")
                {
                    Assert(m.Contains("tier index", StringComparison.Ordinal) && !m.Contains("empire index", StringComparison.Ordinal),
                        $"Misaligned TierIndex meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "Index")
                {
                    Assert(m.Contains("bribe", StringComparison.Ordinal) && m.Contains("index", StringComparison.Ordinal) &&
                           !m.Contains("empire index", StringComparison.Ordinal),
                        $"Misaligned Index meaning on {key}: {meaning}");
                    return;
                }
                if (propName == "EmpireIndex")
                {
                    Assert(m.Contains("empire index", StringComparison.Ordinal) &&
                           !m.Contains("rank", StringComparison.Ordinal) &&
                           !m.Contains("choice", StringComparison.Ordinal),
                        $"Misaligned EmpireIndex meaning on {key}: {meaning}");
                    if (key.Contains("CongressKnownBallotDto", StringComparison.Ordinal))
                        Assert(m.Contains("voter", StringComparison.Ordinal), $"Missing voter role on {key}: {meaning}");
                    return;
                }
                if (propName == "Viewer" || propName == "ViewerEmpireIndex")
                {
                    Assert(m.Contains("viewer", StringComparison.Ordinal) &&
                           !m.Contains("partner", StringComparison.Ordinal) &&
                           !m.Contains("peer", StringComparison.Ordinal) &&
                           !m.Contains("signer", StringComparison.Ordinal) &&
                           !m.Contains("claimant", StringComparison.Ordinal),
                        $"Misaligned viewer role on {key}: {meaning}");
                    return;
                }
                if (propName == "PartnerEmpireIndex" || propName == "OtherEmpireIndex")
                {
                    Assert(m.Contains("partner", StringComparison.Ordinal) &&
                           !m.Contains("viewer", StringComparison.Ordinal) &&
                           !m.Contains("initiator", StringComparison.Ordinal) &&
                           !m.Contains("declarator", StringComparison.Ordinal),
                        $"Misaligned partner/other role on {key}: {meaning}");
                    return;
                }
                if (propName == "Peer")
                {
                    Assert(m.Contains("peer", StringComparison.Ordinal) &&
                           !m.Contains("viewer", StringComparison.Ordinal) &&
                           !m.Contains("initiator", StringComparison.Ordinal) &&
                           !m.Contains("declarator", StringComparison.Ordinal),
                        $"Misaligned peer role on {key}: {meaning}");
                    return;
                }
                if (propName == "SignerEmpireIndex")
                {
                    Assert(m.Contains("signer", StringComparison.Ordinal) &&
                           !m.Contains("viewer", StringComparison.Ordinal) &&
                           !m.Contains("initiator", StringComparison.Ordinal) &&
                           !m.Contains("declarator", StringComparison.Ordinal),
                        $"Misaligned signer role on {key}: {meaning}");
                    return;
                }
                if (propName == "InitiatorEmpireIndex")
                {
                    Assert(m.Contains("initiator", StringComparison.Ordinal) &&
                           !m.Contains("viewer", StringComparison.Ordinal) &&
                           !m.Contains("signer", StringComparison.Ordinal) &&
                           !m.Contains("declarator", StringComparison.Ordinal),
                        $"Misaligned initiator role on {key}: {meaning}");
                    return;
                }
                if (propName == "TargetedEmpireIndex")
                {
                    Assert(m.Contains("targeted", StringComparison.Ordinal) &&
                           !m.Contains("viewer", StringComparison.Ordinal) &&
                           !m.Contains("initiator", StringComparison.Ordinal) &&
                           !m.Contains("declarator", StringComparison.Ordinal),
                        $"Misaligned targeted role on {key}: {meaning}");
                    return;
                }
                if (propName == "DeclaratorEmpireIndex")
                {
                    Assert(m.Contains("declarator", StringComparison.Ordinal) &&
                           !m.Contains("viewer", StringComparison.Ordinal) &&
                           !m.Contains("initiator", StringComparison.Ordinal) &&
                           !m.Contains("targeted", StringComparison.Ordinal),
                        $"Misaligned declarator role on {key}: {meaning}");
                    return;
                }
                if (propName == "ClaimantEmpireIndex")
                {
                    Assert(m.Contains("claimant", StringComparison.Ordinal) &&
                           !m.Contains("viewer", StringComparison.Ordinal) &&
                           !m.Contains("initiator", StringComparison.Ordinal) &&
                           !m.Contains("declarator", StringComparison.Ordinal),
                        $"Misaligned claimant role on {key}: {meaning}");
                    return;
                }
                if (propName == "ThirdPartyEmpireIndex")
                {
                    Assert(m.Contains("third-party", StringComparison.Ordinal) &&
                           !m.Contains("viewer", StringComparison.Ordinal),
                        $"Misaligned third-party role on {key}: {meaning}");
                    return;
                }
                if (propName == "SessionLeaderEmpireIndex")
                {
                    Assert(m.Contains("session leader", StringComparison.Ordinal) &&
                           !m.Contains("choice", StringComparison.Ordinal),
                        $"Misaligned session leader role on {key}: {meaning}");
                    return;
                }
                if (propName == "MySidedEmpireIndex")
                {
                    Assert(m.Contains("side", StringComparison.Ordinal) &&
                           !m.Contains("declarator", StringComparison.Ordinal) &&
                           !m.Contains("targeted", StringComparison.Ordinal),
                        $"Misaligned MySidedEmpireIndex role on {key}: {meaning}");
                    return;
                }
                throw new InvalidOperationException("Unhandled Batch #1 semantic check for " + key);
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (declType, propName) in ExpectedSentinelProps)
            {
                string key = declType.FullName + "." + propName;
                Assert(seen.Add(key), $"Duplicate entry in ExpectedSentinelProps: {key}");
                PropertyInfo? prop = declType.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                Assert(prop != null, $"Missing property via reflection: {key}");
                var attr = prop!.GetCustomAttribute<NativeSentinelAttribute>(inherit: false);
                Assert(attr != null && !string.IsNullOrWhiteSpace(attr.Meaning),
                    $"Missing or empty [NativeSentinel] on {key}");
                AssertSemanticMeaning(key, propName, attr!.Meaning);
            }
        });

        run("MR22-Alpha-2: OrderStartCrisisVote has 0 non-test constructors in src/", () =>
        {
            string root = FindRepoRoot();
            string srcDir = Path.Combine(root, "src");
            var ctorRx = new Regex(
                @"\bnew\s+(?:[\w.]+\.)?OrderStartCrisisVote\b|" +
                @"CreateInstance\s*(?:<[^>]*?OrderStartCrisisVote[^>]*>|\([^)]*OrderStartCrisisVote)");

            var hits = new List<string>();
            foreach (string file in Directory.EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/Tests/", StringComparison.Ordinal) ||
                    rel.Contains("/bin/", StringComparison.Ordinal) ||
                    rel.Contains("/obj/", StringComparison.Ordinal))
                    continue;
                string code = StripCommentsAndStrings(File.ReadAllText(file));
                if (ctorRx.IsMatch(code))
                    hits.Add(rel);
            }
            Assert(hits.Count == 0,
                "Forbidden OrderStartCrisisVote constructor(s) found in non-test src/: " + string.Join(", ", hits));

            string dipOrders = ReadRepo(root, "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs");
            Assert(dipOrders.Contains("new OrderDiplomaticAction", StringComparison.Ordinal),
                "Human OrderDiplomaticAction path for DeclareInternationalCrisis must remain wired.");
        });

        run("MR22-Alpha-3: start_crisis_vote stays blocked and ReligionFailureFlags stays distinct from EmpireMiscFlags", () =>
        {
            string root = FindRepoRoot();
            string dipOrders = ReadRepo(root, "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs");
            string voteBinding = ReadRepo(root, "src/PlayerScope/BridgeGuard/VoteBinding.cs");
            string socDiag = ReadRepo(root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.SocietyAndProgression.cs");

            Assert(dipOrders.Contains("NativeOrders17.md:9", StringComparison.Ordinal) &&
                   dipOrders.Contains("case \"start_crisis_vote\": return Fail(actionId,actionType,\"Use the available DeclareInternationalCrisis action in diplomacy.\");", StringComparison.Ordinal),
                "DiplomacyAndCongressOrders.cs must block start_crisis_vote and cite NativeOrders17.md:9.");

            Assert(voteBinding.Contains("NativeOrders17.md:9", StringComparison.Ordinal) &&
                   voteBinding.Contains("(order==\"vote_congress\" && (action==\"start_civic_vote\" || action==\"start_crisis_vote\")))return null;", StringComparison.Ordinal),
                "VoteBinding.cs must block start_crisis_vote and cite NativeOrders17.md:9.");

            var meta = new TurnMetaAndVictoryState
            {
                GameId = "mr22-test",
                LoadId = "mr22-load",
                Turn = 10,
                EmpireIndex = 0
            };
            var congress = new InternationalVoteStateDto
            {
                SnapshotKnown = true,
                ViewerEmpireIndex = 0,
                Options = new List<CongressOptionDto>
                {
                    new CongressOptionDto { ViewerEmpireIndex = 0, Action = "start_crisis_vote", EmpireIndex = 1 }
                },
                ActiveCrisisVotes = new List<InternationalCrisisVoteDto>(),
                IdeologicalConsensuses = new List<IdeologicalConsensusDto>()
            };
            var p = new Dictionary<string, string> { { "action", "start_crisis_vote" }, { "targetedEmpireIndex", "1" } };
            Assert(VoteBinding.Select(meta, congress, "vote_congress", p, out string rev1) == null && rev1 == string.Empty,
                "VoteBinding.Select must reject vote_congress/start_crisis_vote.");
            Assert(VoteBinding.Select(meta, congress, "start_crisis_vote", p, out string rev2) == null && rev2 == string.Empty,
                "VoteBinding.Select must reject direct start_crisis_vote.");

            string socCode = StripCommentsAndStrings(socDiag);
            Assert(socCode.Contains("ReligionFailureFlags", StringComparison.Ordinal) &&
                   !socCode.Contains("EmpireMiscFlags", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.SocietyAndProgression.cs must keep ReligionFailureFlags code strictly distinct from EmpireMiscFlags.");
            Assert(socDiag.Contains("HasUnlockedReligion=1024", StringComparison.Ordinal) &&
                   socDiag.Contains("IsAtheist=16384", StringComparison.Ordinal) &&
                   socDiag.Contains("IsSecular=32768", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.SocietyAndProgression.cs must document the raw EmpireMiscFlags bits distinctly from ReligionFailureFlags.");
        });

        run("MR22-Alpha-4: net472 C# 7.3 hygiene, line endings, delimiters, and <= 1,000L across all 14 edited files", () =>
        {
            string root = FindRepoRoot();
            foreach (string rel in Batch1ContractsFiles.Concat(Task2Files))
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                if (rel == "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs")
                {
                    int crlf = 0, bareLf = 0;
                    for (int i = 0; i < bytes.Length; i++)
                    {
                        if (bytes[i] == (byte)'\n')
                        {
                            if (i > 0 && bytes[i - 1] == (byte)'\r') crlf++;
                            else bareLf++;
                        }
                    }
                    Assert(crlf > 0 && bareLf == 0, $"Expected CRLF-only line endings in {rel} (crlf={crlf}, lf={bareLf}).");
                }
                else
                {
                    Assert(!bytes.Contains((byte)'\r'), $"Expected LF-only line endings in {rel}.");
                }

                string text = Encoding.UTF8.GetString(bytes);
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount <= 1000, $"{rel} exceeds 1,000L cap ({lineCount}L).");

                string code = StripCommentsAndStrings(text);
                int braceBalance = code.Count(c => c == '{') - code.Count(c => c == '}');
                int parenBalance = code.Count(c => c == '(') - code.Count(c => c == ')');
                Assert(braceBalance == 0 && parenBalance == 0,
                    $"Unbalanced delimiters in {rel}: brace={braceBalance}, paren={parenBalance}.");
                Assert(!Regex.IsMatch(code, @"\b(?:float|double)\.IsFinite\b"),
                    $"Forbidden IsFinite call in net472 file: {rel}");
                Assert(!Regex.IsMatch(code, @"\bis\s+not\b"),
                    $"Forbidden C# 9 'is not' pattern in net472 file: {rel}");
            }
        });
    }
}
