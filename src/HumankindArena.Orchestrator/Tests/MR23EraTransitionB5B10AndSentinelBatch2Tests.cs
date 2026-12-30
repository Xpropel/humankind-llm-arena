using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-23 Alpha verification suite:
/// 1) [NativeSentinel] Batch #2 across 9 Contracts files (exact 54 properties, incl. 4 [IgnoreDataMember]
///    placement checks where [NativeSentinel] sits immediately above the property line), plus semantic
///    keyword checks matching exact property type and empire role, and MR22 P2-4 ConditionIndex annotation.
/// 2) B5 defense-in-depth guards in ProgressionAndEventsOrders.cs and read-only viewer-scoped
///    orphaned-lock detector in CultureReadings.cs (zero mutation, zero foreign empire leak).
/// 3) B10 TheoreticalTurnCount div-by-zero warning predicate in MatchRulesExtractor.cs ([ERRATA-2]/[ERRATA-3]).
/// 4) OrderInstantChangeFaction has 0 non-test constructors in src/, [ERRATA-1] comments are accurate,
///    and all 13 edited production files satisfy net472 C# 7.3 hygiene, line endings, delimiters, and <= 1,000L.
/// </summary>
public static class MR23EraTransitionB5B10AndSentinelBatch2Tests
{
    private static readonly string[] Batch2ContractsFiles =
    {
        "src/HumankindArena.Contracts/DiplomaticOfferModels.cs",
        "src/HumankindArena.Contracts/DiplomaticReputation.cs",
        "src/HumankindArena.Contracts/EmpireCompleteHumanView.cs",
        "src/HumankindArena.Contracts/EmpireInfoExtraModels.cs",
        "src/HumankindArena.Contracts/PowerInvestorRules.cs",
        "src/HumankindArena.Contracts/ProgressionAndSocietyModels.ReligionWondersEvents.cs",
        "src/HumankindArena.Contracts/ProgressionAndSocietyModels.cs",
        "src/HumankindArena.Contracts/TradeRouteDetailModels.cs",
        "src/HumankindArena.Contracts/WarDiplomacyDetailModels.cs"
    };

    private static readonly string[] ExtraEditedFiles =
    {
        "src/HumankindArena.Contracts/DefinitionInspectionModels.cs",
        "src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs",
        "src/HumankindLLMBridge/Extractors/CultureReadings.cs",
        "src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs"
    };

    private static readonly (Type DeclaringType, string PropertyName, bool HasIgnoreDataMember)[] ExpectedBatch2Props =
    {
        // DiplomaticOfferModels.cs (10)
        (typeof(GiftPropositionDto), nameof(GiftPropositionDto.InitiatorEmpireIndex), false),
        (typeof(GiftPropositionDto), nameof(GiftPropositionDto.OtherEmpireIndex), false),
        (typeof(SurrenderPropositionDto), nameof(SurrenderPropositionDto.WinnerEmpireIndex), false),
        (typeof(SurrenderPropositionDto), nameof(SurrenderPropositionDto.LoserEmpireIndex), false),
        (typeof(SurrenderPropositionDto), nameof(SurrenderPropositionDto.EmpireToFill), false),
        (typeof(SurrenderTerritoryTermDto), nameof(SurrenderTerritoryTermDto.TerritoryIndex), false),
        (typeof(SurrenderDemandTermDto), nameof(SurrenderDemandTermDto.DemandIndex), false),
        (typeof(SurrenderDemandTermDto), nameof(SurrenderDemandTermDto.NumberOfGrievances), false),
        (typeof(SurrenderDemandTermDto), nameof(SurrenderDemandTermDto.ClaimCreated), false),
        (typeof(SurrenderDemandTermDto), nameof(SurrenderDemandTermDto.TargetTerritoryIndex), false),
        // DiplomaticReputation.cs (3)
        (typeof(DiplomaticReputation), nameof(DiplomaticReputation.Viewer), false),
        (typeof(DiplomaticReputation), nameof(DiplomaticReputation.Owner), false),
        (typeof(DiplomaticReputation), nameof(DiplomaticReputation.Turn), false),
        // EmpireCompleteHumanView.cs (3)
        (typeof(TurnMetaAndVictoryState), nameof(TurnMetaAndVictoryState.EmpireIndex), false),
        (typeof(FameStandingDto), nameof(FameStandingDto.EraStarsCount), false),
        (typeof(FameStandingDto), nameof(FameStandingDto.EraStarsRequired), false),
        // EmpireInfoExtraModels.cs (6)
        (typeof(EmpireInfoExtraDto), nameof(EmpireInfoExtraDto.CapitalSettlementIndex), false),
        (typeof(MercenaryInfoDto), nameof(MercenaryInfoDto.MercenaryIndex), true),
        (typeof(MercenaryInfoDto), nameof(MercenaryInfoDto.PoolAllocationIndex), true),
        (typeof(MercenaryInfoDto), nameof(MercenaryInfoDto.RenterEmpireIndex), false),
        (typeof(MercenaryInfoDto), nameof(MercenaryInfoDto.LenderEmpireIndex), false),
        (typeof(MercenaryInfoDto), nameof(MercenaryInfoDto.OriginalLenderEmpireIndex), false),
        // PowerInvestorRules.cs (6)
        (typeof(PowerInvestorDto), nameof(PowerInvestorDto.ViewerEmpireIndex), false),
        (typeof(PowerInvestorDto), nameof(PowerInvestorDto.Turn), false),
        (typeof(InvestmentQuoteDto), nameof(InvestmentQuoteDto.ViewerEmpireIndex), false),
        (typeof(InvestmentQuoteDto), nameof(InvestmentQuoteDto.OwnerEmpireIndex), false),
        (typeof(InvestmentQuoteDto), nameof(InvestmentQuoteDto.TileIndex), false),
        (typeof(InvestmentQuoteDto), nameof(InvestmentQuoteDto.DepositIndex), false),
        // ProgressionAndSocietyModels.ReligionWondersEvents.cs (10)
        (typeof(ReligionCompleteState), nameof(ReligionCompleteState.StateReligionIndex), false),
        (typeof(ReligionCompleteState), nameof(ReligionCompleteState.MaxTenetTierIndex), false),
        (typeof(WondersAndProjectsState), nameof(WondersAndProjectsState.ClaimableWondersTotalCount), false),
        (typeof(ArtificialWonderDto), nameof(ArtificialWonderDto.BuiltTileIndex), false),
        (typeof(ArtificialWonderDto), nameof(ArtificialWonderDto.EraAtWhichItWasClaimed), false),
        (typeof(ArtificialWonderDto), nameof(ArtificialWonderDto.Column), false),
        (typeof(ArtificialWonderDto), nameof(ArtificialWonderDto.Row), false),
        (typeof(ArtificialWonderDto), nameof(ArtificialWonderDto.EmpireWideConstructionIndex), true),
        (typeof(EmpireWideConstructionDto), nameof(EmpireWideConstructionDto.PoolAllocationIndex), true),
        (typeof(TurnNotificationDto), nameof(TurnNotificationDto.FirstSeenTurn), false),
        // ProgressionAndSocietyModels.cs (5)
        (typeof(EconomyAndResourcesState), nameof(EconomyAndResourcesState.TopPolluterEmpireIndex), false),
        (typeof(GlobalPollutionParticipantDto), nameof(GlobalPollutionParticipantDto.EmpireIndex), false),
        (typeof(TerritoryBeliefDto), nameof(TerritoryBeliefDto.DominantIndex), false),
        (typeof(TerritoryBeliefDto), nameof(TerritoryBeliefDto.ContestantBeliefIndex), false),
        (typeof(TerritoryBeliefDto), nameof(TerritoryBeliefDto.ContestantCultureEmpireIndex), false),
        // TradeRouteDetailModels.cs (3)
        (typeof(TradeRouteDetailDto), nameof(TradeRouteDetailDto.OriginEmpireIndex), false),
        (typeof(TradeRouteDetailDto), nameof(TradeRouteDetailDto.DestinationEmpireIndex), false),
        (typeof(TradeRouteDetailDto), nameof(TradeRouteDetailDto.DepositOwnerIndex), false),
        // WarDiplomacyDetailModels.cs (8)
        (typeof(DiplomaticDetailRequest), nameof(DiplomaticDetailRequest.Viewer), false),
        (typeof(DiplomaticDetailRequest), nameof(DiplomaticDetailRequest.Partner), false),
        (typeof(DiplomaticDetailRequest), nameof(DiplomaticDetailRequest.Turn), false),
        (typeof(WarScoreSideBreakdownDto), nameof(WarScoreSideBreakdownDto.EmpireIndex), false),
        (typeof(WarScoreSideBreakdownDto), nameof(WarScoreSideBreakdownDto.OpponentEmpireIndex), false),
        (typeof(MoraleSideBreakdownDto), nameof(MoraleSideBreakdownDto.EmpireIndex), false),
        (typeof(MoraleSideBreakdownDto), nameof(MoraleSideBreakdownDto.OpponentEmpireIndex), false),
        (typeof(DiplomaticDetailResponse), nameof(DiplomaticDetailResponse.SandboxFrame), false)
    };

    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR23-Alpha assertion failed: " + message);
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

        static void AssertSemanticMeaning(string key, string propName, string meaning)
        {
            string m = meaning.ToLowerInvariant();
            if (propName == "SandboxFrame")
            {
                Assert(m.Contains("sandboxframe", StringComparison.Ordinal) &&
                       !m.Contains("turn", StringComparison.Ordinal) &&
                       !m.Contains("empire index", StringComparison.Ordinal),
                    $"Misaligned SandboxFrame meaning on {key}: {meaning}");
                return;
            }
            if (propName == "Turn" || propName == "FirstSeenTurn")
            {
                Assert(m.Contains("turn", StringComparison.Ordinal) &&
                       !m.Contains("empire index", StringComparison.Ordinal) &&
                       !m.Contains("sandboxframe", StringComparison.Ordinal),
                    $"Misaligned Turn meaning on {key}: {meaning}");
                if (propName == "FirstSeenTurn")
                    Assert(m.Contains("first-seen", StringComparison.Ordinal) && m.Contains("non-native", StringComparison.Ordinal),
                        $"FirstSeenTurn must note non-native cache semantics on {key}: {meaning}");
                return;
            }
            if (propName == "InitiatorEmpireIndex")
            {
                Assert(m.Contains("initiator", StringComparison.Ordinal) && !m.Contains("viewer", StringComparison.Ordinal) &&
                       !m.Contains("recipient", StringComparison.Ordinal) && !m.Contains("loser", StringComparison.Ordinal),
                    $"Misaligned InitiatorEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "OtherEmpireIndex")
            {
                Assert((m.Contains("recipient", StringComparison.Ordinal) || m.Contains("other empire", StringComparison.Ordinal)) &&
                       !m.Contains("viewer", StringComparison.Ordinal) && !m.Contains("initiator", StringComparison.Ordinal),
                    $"Misaligned OtherEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "WinnerEmpireIndex")
            {
                Assert(m.Contains("winner", StringComparison.Ordinal) && !m.Contains("loser", StringComparison.Ordinal),
                    $"Misaligned WinnerEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "LoserEmpireIndex")
            {
                Assert(m.Contains("loser", StringComparison.Ordinal) && !m.Contains("winner", StringComparison.Ordinal),
                    $"Misaligned LoserEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "EmpireToFill")
            {
                Assert(m.Contains("empire-to-fill", StringComparison.Ordinal),
                    $"Misaligned EmpireToFill on {key}: {meaning}");
                return;
            }
            if (propName == "TerritoryIndex" || propName == "TargetTerritoryIndex")
            {
                Assert(m.Contains("territory index", StringComparison.Ordinal) && !m.Contains("empire index", StringComparison.Ordinal),
                    $"Misaligned territory index on {key}: {meaning}");
                return;
            }
            if (propName == "DemandIndex")
            {
                Assert(m.Contains("demand", StringComparison.Ordinal) && m.Contains("index", StringComparison.Ordinal),
                    $"Misaligned DemandIndex on {key}: {meaning}");
                return;
            }
            if (propName == "NumberOfGrievances")
            {
                Assert(m.Contains("grievance count", StringComparison.Ordinal) && m.Contains("non-native", StringComparison.Ordinal),
                    $"Misaligned NumberOfGrievances on {key}: {meaning}");
                return;
            }
            if (propName == "ClaimCreated")
            {
                Assert(m.Contains("claim-created", StringComparison.Ordinal) && !m.Contains("territory index", StringComparison.Ordinal),
                    $"Misaligned ClaimCreated on {key}: {meaning}");
                return;
            }
            if (propName == "Viewer" || propName == "ViewerEmpireIndex")
            {
                Assert(m.Contains("viewer", StringComparison.Ordinal) && !m.Contains("partner", StringComparison.Ordinal) &&
                       !m.Contains("owner", StringComparison.Ordinal),
                    $"Misaligned viewer role on {key}: {meaning}");
                return;
            }
            if (propName == "Owner" || propName == "OwnerEmpireIndex")
            {
                Assert(m.Contains("owner", StringComparison.Ordinal) && !m.Contains("viewer", StringComparison.Ordinal) &&
                       !m.Contains("partner", StringComparison.Ordinal),
                    $"Misaligned owner role on {key}: {meaning}");
                return;
            }
            if (propName == "Partner")
            {
                Assert(m.Contains("partner", StringComparison.Ordinal) && !m.Contains("viewer", StringComparison.Ordinal),
                    $"Misaligned partner role on {key}: {meaning}");
                return;
            }
            if (propName == "OpponentEmpireIndex")
            {
                Assert(m.Contains("opponent", StringComparison.Ordinal) && !m.Contains("viewer", StringComparison.Ordinal),
                    $"Misaligned opponent role on {key}: {meaning}");
                return;
            }
            if (propName == "EmpireIndex")
            {
                Assert(m.Contains("empire index", StringComparison.Ordinal) && !m.Contains("rank", StringComparison.Ordinal) &&
                       !m.Contains("opponent", StringComparison.Ordinal),
                    $"Misaligned EmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "EraStarsCount")
            {
                Assert(m.Contains("era star count", StringComparison.Ordinal) && m.Contains("non-native", StringComparison.Ordinal),
                    $"Misaligned EraStarsCount on {key}: {meaning}");
                return;
            }
            if (propName == "EraStarsRequired")
            {
                Assert(m.Contains("era star requirement", StringComparison.Ordinal) && m.Contains("non-native", StringComparison.Ordinal),
                    $"Misaligned EraStarsRequired on {key}: {meaning}");
                return;
            }
            if (propName == "CapitalSettlementIndex")
            {
                Assert(m.Contains("capitalsettlementindex", StringComparison.Ordinal),
                    $"Misaligned CapitalSettlementIndex on {key}: {meaning}");
                return;
            }
            if (propName == "MercenaryIndex")
            {
                Assert(m.Contains("mercenary pool index", StringComparison.Ordinal),
                    $"Misaligned MercenaryIndex on {key}: {meaning}");
                return;
            }
            if (propName == "PoolAllocationIndex")
            {
                Assert(m.Contains("poolallocationindex", StringComparison.Ordinal) && m.Contains("unallocated", StringComparison.Ordinal),
                    $"Misaligned PoolAllocationIndex on {key}: {meaning}");
                return;
            }
            if (propName == "RenterEmpireIndex")
            {
                Assert(m.Contains("renter", StringComparison.Ordinal) && !m.Contains("lender", StringComparison.Ordinal),
                    $"Misaligned RenterEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "LenderEmpireIndex")
            {
                Assert(m.Contains("lender", StringComparison.Ordinal) && !m.Contains("renter", StringComparison.Ordinal) &&
                       !m.Contains("original", StringComparison.Ordinal),
                    $"Misaligned LenderEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "OriginalLenderEmpireIndex")
            {
                Assert(m.Contains("original lender", StringComparison.Ordinal) && !m.Contains("renter", StringComparison.Ordinal),
                    $"Misaligned OriginalLenderEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "TileIndex" || propName == "BuiltTileIndex")
            {
                Assert(m.Contains("tile index", StringComparison.Ordinal) && !m.Contains("deposit index", StringComparison.Ordinal),
                    $"Misaligned tile index on {key}: {meaning}");
                return;
            }
            if (propName == "DepositIndex")
            {
                Assert(m.Contains("deposit index", StringComparison.Ordinal) && !m.Contains("tile index", StringComparison.Ordinal),
                    $"Misaligned DepositIndex on {key}: {meaning}");
                return;
            }
            if (propName == "StateReligionIndex")
            {
                Assert(m.Contains("religionindex", StringComparison.Ordinal),
                    $"Misaligned StateReligionIndex on {key}: {meaning}");
                return;
            }
            if (propName == "MaxTenetTierIndex")
            {
                Assert(m.Contains("tenet tier", StringComparison.Ordinal),
                    $"Misaligned MaxTenetTierIndex on {key}: {meaning}");
                return;
            }
            if (propName == "ClaimableWondersTotalCount")
            {
                Assert(m.Contains("wonder count", StringComparison.Ordinal) && m.Contains("non-native", StringComparison.Ordinal),
                    $"Misaligned ClaimableWondersTotalCount on {key}: {meaning}");
                return;
            }
            if (propName == "EraAtWhichItWasClaimed")
            {
                Assert(m.Contains("eraatwhichitwasclaimed", StringComparison.Ordinal),
                    $"Misaligned EraAtWhichItWasClaimed on {key}: {meaning}");
                return;
            }
            if (propName == "Column")
            {
                Assert(m.Contains("column", StringComparison.Ordinal) && !m.Contains("row", StringComparison.Ordinal),
                    $"Misaligned Column on {key}: {meaning}");
                return;
            }
            if (propName == "Row")
            {
                Assert(m.Contains("row", StringComparison.Ordinal) && !m.Contains("column", StringComparison.Ordinal),
                    $"Misaligned Row on {key}: {meaning}");
                return;
            }
            if (propName == "EmpireWideConstructionIndex")
            {
                Assert(m.Contains("global construction pool index", StringComparison.Ordinal),
                    $"Misaligned EmpireWideConstructionIndex on {key}: {meaning}");
                return;
            }
            if (propName == "TopPolluterEmpireIndex")
            {
                Assert(m.Contains("polluter", StringComparison.Ordinal) && m.Contains("empire index", StringComparison.Ordinal),
                    $"Misaligned TopPolluterEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "DominantIndex")
            {
                Assert(m.Contains("dominant belief index", StringComparison.Ordinal),
                    $"Misaligned DominantIndex on {key}: {meaning}");
                return;
            }
            if (propName == "ContestantBeliefIndex")
            {
                Assert(m.Contains("contestant belief index", StringComparison.Ordinal),
                    $"Misaligned ContestantBeliefIndex on {key}: {meaning}");
                return;
            }
            if (propName == "ContestantCultureEmpireIndex")
            {
                Assert(m.Contains("contestant culture empire index", StringComparison.Ordinal),
                    $"Misaligned ContestantCultureEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "OriginEmpireIndex")
            {
                Assert(m.Contains("origin empire index", StringComparison.Ordinal) && !m.Contains("destination", StringComparison.Ordinal),
                    $"Misaligned OriginEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "DestinationEmpireIndex")
            {
                Assert(m.Contains("destination empire index", StringComparison.Ordinal) && !m.Contains("origin", StringComparison.Ordinal),
                    $"Misaligned DestinationEmpireIndex on {key}: {meaning}");
                return;
            }
            if (propName == "DepositOwnerIndex")
            {
                Assert(m.Contains("deposit owner empire index", StringComparison.Ordinal),
                    $"Misaligned DepositOwnerIndex on {key}: {meaning}");
                return;
            }
            throw new InvalidOperationException("Unhandled Batch #2 semantic check for " + key);
        }

        run("MR23-Alpha-1: All 54 Batch #2 [NativeSentinel] props (incl. 4 [IgnoreDataMember]) and P2-4 ConditionIndex are accurate", () =>
        {
            string root = FindRepoRoot();
            Assert(Batch2ContractsFiles.Length == 9, "Batch #2 must span exactly 9 Contracts files.");
            Assert(ExpectedBatch2Props.Length == 54, "ExpectedBatch2Props must contain exactly 54 entries.");
            Assert(ExpectedBatch2Props.Count(p => p.HasIgnoreDataMember) == 4,
                "Batch #2 must contain exactly 4 [IgnoreDataMember] properties.");

            var attrRx = new Regex(@"^\s*\[NativeSentinel\(""([^""]+)""\)\]\s*$");
            var ignoreRx = new Regex(@"^\s*\[System\.Runtime\.Serialization\.IgnoreDataMember\]\s*$");
            int sourceCount = 0;
            int ignorePlacementCount = 0;
            foreach (string rel in Batch2ContractsFiles)
            {
                string[] lines = File.ReadAllLines(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!Regex.IsMatch(lines[i], @"=\s*-1\s*;")) continue;
                    sourceCount++;
                    Assert(i > 0, $"Missing [NativeSentinel] above line {i + 1} in {rel}.");
                    Match m = attrRx.Match(lines[i - 1]);
                    Assert(m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value),
                        $"Invalid or empty [NativeSentinel] at lines[i-1] above line {i + 1} in {rel}: {lines[i - 1]}");
                    if (i > 1 && ignoreRx.IsMatch(lines[i - 2]))
                        ignorePlacementCount++;
                }
            }
            Assert(sourceCount == 54, $"Expected 54 '= -1;' properties in Batch #2 source scan, found {sourceCount}.");
            Assert(ignorePlacementCount == 4,
                $"Expected all 4 [IgnoreDataMember] properties to sit at lines[i-2] with [NativeSentinel] at lines[i-1], found {ignorePlacementCount}.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (declType, propName, hasIgnore) in ExpectedBatch2Props)
            {
                string key = declType.FullName + "." + propName;
                Assert(seen.Add(key), $"Duplicate entry in ExpectedBatch2Props: {key}");
                PropertyInfo? prop = declType.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                Assert(prop != null, $"Missing property via reflection: {key}");
                var attr = prop!.GetCustomAttribute<NativeSentinelAttribute>(inherit: false);
                Assert(attr != null && !string.IsNullOrWhiteSpace(attr.Meaning),
                    $"Missing or empty [NativeSentinel] on {key}");
                Assert((prop!.GetCustomAttribute<IgnoreDataMemberAttribute>(inherit: false) != null) == hasIgnore,
                    $"Unexpected [IgnoreDataMember] state on {key}");
                AssertSemanticMeaning(key, propName, attr!.Meaning);
            }

            // MR22 P2-4: DefinitionEffectGroupDto.ConditionIndex retains -1 unconditional sentinel (distinct from null missing) and is annotated.
            var group = new DefinitionEffectGroupDto();
            Assert(group.ConditionIndex == -1, "DefinitionEffectGroupDto.ConditionIndex must preserve -1 unconditional default for live callers/tests.");
            PropertyInfo? condProp = typeof(DefinitionEffectGroupDto).GetProperty(nameof(DefinitionEffectGroupDto.ConditionIndex));
            var condAttr = condProp?.GetCustomAttribute<NativeSentinelAttribute>(inherit: false);
            Assert(condAttr != null && condAttr.Meaning.ToLowerInvariant().Contains("unconditional", StringComparison.Ordinal),
                "DefinitionEffectGroupDto.ConditionIndex must carry [NativeSentinel] noting unconditional/legacy -1 semantics.");
            string[] defLines = File.ReadAllLines(Path.Combine(root, "src/HumankindArena.Contracts/DefinitionInspectionModels.cs"));
            int condLine = Array.FindIndex(defLines, l => l.Contains("public int? ConditionIndex { get; set; } = -1;", StringComparison.Ordinal));
            Assert(condLine > 0 && attrRx.IsMatch(defLines[condLine - 1]),
                "DefinitionInspectionModels.cs must place [NativeSentinel] immediately above ConditionIndex.");
        });

        run("MR23-Alpha-2: B5 guards and read-only viewer-scoped orphaned-lock detector (zero mutation, zero foreign leak)", () =>
        {
            var ec = new EraAndCultureState();
            Assert(ec.CultureLockLeakWarnings != null && ec.CultureLockLeakWarnings.Count == 0,
                "EraAndCultureState.CultureLockLeakWarnings must initialize empty and non-null.");

            string root = FindRepoRoot();
            string orders = ReadRepo(root, "src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs");
            Assert(orders.Contains("StrictInput.Forbid(p,\"defer\",\"ignoreFactionStatus\");", StringComparison.Ordinal),
                "ProgressionAndEventsOrders.cs must forbid ignoreFactionStatus.");
            Assert(orders.Contains("!StaticString.IsNullOrEmpty(prior.NextName.Value)", StringComparison.Ordinal),
                "ProgressionAndEventsOrders.cs must retain non-empty NextName defense-in-depth guard.");
            Assert(orders.Contains("if (change.IgnoreFactionStatus) return Fail(actionId,actionType,\"Normal player culture checks are unavailable.\");", StringComparison.Ordinal),
                "ProgressionAndEventsOrders.cs must reject IgnoreFactionStatus=true.");

            string readings = ReadRepo(root, "src/HumankindLLMBridge/Extractors/CultureReadings.cs");
            Assert(readings.Contains("lockedFactionByLockingEmpireIndex", StringComparison.Ordinal) &&
                   readings.Contains("FindOwnOrphanedCultureLocks", StringComparison.Ordinal) &&
                   readings.Contains("ReadOwnOrphanedCultureLocks(view);", StringComparison.Ordinal) &&
                   readings.Contains("if (kv.Value != viewer) continue;", StringComparison.Ordinal) &&
                   readings.Contains("if (kv.Value != viewerEmpireIndex) continue;", StringComparison.Ordinal) &&
                   readings.Contains("\"CultureLockLeak:\" + cultureName", StringComparison.Ordinal) &&
                   readings.Contains("SocietyRead.Unavailable();", StringComparison.Ordinal),
                "CultureReadings.cs must run read-only viewer-scoped B5 orphaned-lock detection using lockedFactionByLockingEmpireIndex.");

            string readingsCode = StripCommentsAndStrings(readings);
            Assert(!readingsCode.Contains("LockFaction(", StringComparison.Ordinal) &&
                   !readingsCode.Contains("UnlockFaction(", StringComparison.Ordinal) &&
                   !readingsCode.Contains("dict.Add(", StringComparison.Ordinal) &&
                   !readingsCode.Contains("dict.Remove(", StringComparison.Ordinal) &&
                   !readingsCode.Contains("dict.Clear(", StringComparison.Ordinal),
                "CultureReadings.cs B5 detector must be strictly read-only (zero dictionary mutation / lock calls).");
            Assert(readings.Contains("string.Equals(cultureName, currentFactionName, StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   readings.Contains("string.Equals(cultureName, nextFactionName, StringComparison.Ordinal)", StringComparison.Ordinal),
                "CultureReadings.cs B5 detector must exclude both CurrentFactionName and NextFactionName.");
        });

        run("MR23-Alpha-3: B10 TheoreticalTurnCount div-by-zero warning respects [ERRATA-2] and notes [ERRATA-3]", () =>
        {
            string root = FindRepoRoot();
            string extractor = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs");
            Assert(extractor.Contains("ShouldWarnInvalidTheoreticalTurnCount(era.BaseGlobalEraThreshold, era.TheoreticalTurnCount)", StringComparison.Ordinal) &&
                   extractor.Contains("dto.Warnings.Add(\"Era.InvalidTheoreticalTurnCount.\" + era.EraIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));", StringComparison.Ordinal) &&
                   extractor.Contains("baseGlobalEraThreshold > 0 && theoreticalTurnCount <= 0", StringComparison.Ordinal),
                "MatchRulesExtractor.cs must emit Era.InvalidTheoreticalTurnCount.<EraIndex> iff BaseGlobalEraThreshold > 0 && TheoreticalTurnCount <= 0.");
            Assert(extractor.Contains("[ERRATA-2 / B10]", StringComparison.Ordinal) &&
                   extractor.Contains("V_0 = 1.0f", StringComparison.Ordinal) &&
                   extractor.Contains("[ERRATA-3]", StringComparison.Ordinal) &&
                   extractor.Contains("FixedPoint.Round", StringComparison.Ordinal),
                "MatchRulesExtractor.cs must document [ERRATA-2] threshold skip and [ERRATA-3] rounding asymmetry.");
            Assert(extractor.Contains("src.Warnings.Where(w => !w.StartsWith(\"SessionOptions.\", StringComparison.Ordinal)).ToList()", StringComparison.Ordinal),
                "MatchRulesExtractor.cs CloneWithDynamicFields must preserve Era.InvalidTheoreticalTurnCount warnings.");

            var snap = new MatchRulesSnapshotDto();
            Assert(snap.Warnings != null && snap.Warnings.Count == 0,
                "MatchRulesSnapshotDto.Warnings must initialize empty and non-null.");
        });

        run("MR23-Alpha-4: OrderInstantChangeFaction has 0 non-test ctors, [ERRATA-1] comment, and net472 hygiene across 13 edited files", () =>
        {
            string root = FindRepoRoot();
            string srcDir = Path.Combine(root, "src");
            var ctorRx = new Regex(
                @"\bnew\s+(?:[\w.]+\.)?OrderInstantChangeFaction\b|" +
                @"CreateInstance\s*(?:<[^>]*?OrderInstantChangeFaction[^>]*>|\([^)]*OrderInstantChangeFaction)");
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
                "Forbidden OrderInstantChangeFaction constructor(s) found in non-test src/: " + string.Join(", ", hits));

            string orders = ReadRepo(root, "src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs");
            Assert(orders.Contains("[ERRATA-1 / B5]", StringComparison.Ordinal) &&
                   orders.Contains("LockedByEra (16)", StringComparison.Ordinal) &&
                   orders.Contains("IgnoreFactionStatus=false", StringComparison.Ordinal) &&
                   orders.Contains("IgnoreFactionStatus=true", StringComparison.Ordinal) &&
                   orders.Contains("OrderInstantChangeFaction", StringComparison.Ordinal) &&
                   orders.Contains("Dictionary.Add", StringComparison.Ordinal),
                "ProgressionAndEventsOrders.cs must accurately document [ERRATA-1] LockedByEra/IgnoreFactionStatus/Dictionary.Add semantics.");

            foreach (string rel in Batch2ContractsFiles.Concat(ExtraEditedFiles))
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                if (rel == "src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs")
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
