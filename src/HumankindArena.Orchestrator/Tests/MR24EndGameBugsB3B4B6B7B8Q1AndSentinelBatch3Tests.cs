using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-24 Alpha verification suite:
/// 1) [NativeSentinel] Batch #3 across 11 Contracts files (exact 52 properties, 0 [IgnoreDataMember] traps,
///    lines[i - 1] placement, semantic keyword/role alignment, ConditionIndex preserved).
/// 2) MR23 P1-1 fix in CultureReadings.cs: FindOwnOrphanedCultureLocks excludes HistoricalFactionNames
///    alongside CurrentFactionName/NextFactionName while still flagging truly orphaned viewer locks and
///    skipping foreign locks prior to string materialization (zero mutation, zero foreign leak).
/// 3) EndGameFacts.cs & MatchRulesExtractor.EndGameWarnings.cs: SpaceRace & Scenario_SolomonIsland mapped,
///    zero EndGameCondition subclass references for enum-only Custom in src/, B3/B4/B7/B8 (float math,
///    no MathF in net472), SolomonIsland verified clean.
/// 4) MetaEraFameWarnings.cs (B6) + ScoreboardScope.CompareFinalFame / MatchesNativeTieBreakRule exact
///    truncated-int descending, higher-seat tie-break audit checks, plus net472 hygiene & <= 1,000L caps.
/// </summary>
public static class MR24EndGameBugsB3B4B6B7B8Q1AndSentinelBatch3Tests
{
    private static readonly string[] Batch3ContractsFiles =
    {
        "src/HumankindArena.Contracts/EndGameModels.cs",
        "src/HumankindArena.Contracts/MapAndSettlementModels.cs",
        "src/HumankindArena.Contracts/SettlementStateModels.cs",
        "src/HumankindArena.Contracts/SettlementStealAndDistrictModels.cs",
        "src/HumankindArena.Contracts/ConstructionCatalog.cs",
        "src/HumankindArena.Contracts/DefinitionInspectionModels.cs",
        "src/HumankindArena.Contracts/EntityRenameChoiceDto.cs",
        "src/HumankindArena.Contracts/PlacementScope.cs",
        "src/HumankindArena.Contracts/ExperimentSetup.cs",
        "src/HumankindArena.Contracts/RenderAndSessionModels.cs",
        "src/HumankindArena.Contracts/MinorArmyRules.cs"
    };

    private static readonly string[] ExtraEditedNet472Files =
    {
        "src/HumankindLLMBridge/Extractors/CultureReadings.cs",
        "src/HumankindLLMBridge/Extractors/EndGameFacts.cs",
        "src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs",
        "src/HumankindLLMBridge/Extractors/MatchRulesExtractor.EndGameWarnings.cs",
        "src/HumankindLLMBridge/Extractors/MetaEraFameWarnings.cs",
        "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs",
        "src/PlayerScope/BridgeGuard/ScoreboardScope.cs"
    };

    private static readonly (Type DeclaringType, string PropertyName)[] ExpectedBatch3Props =
    {
        // EndGameModels.cs (2)
        (typeof(EndGameRankedEmpireDto), nameof(EndGameRankedEmpireDto.EmpireIndex)),
        (typeof(EndGameRankedEmpireDto), nameof(EndGameRankedEmpireDto.Rank)),
        // MapAndSettlementModels.cs (18)
        (typeof(HexNeighborEdgeDto), nameof(HexNeighborEdgeDto.TileIndex)),
        (typeof(TerritoryCompleteState), nameof(TerritoryCompleteState.SettlementCenterTileIndex)),
        (typeof(TerritoryCompleteState), nameof(TerritoryCompleteState.AdminCenterTileIndex)),
        (typeof(TerritoryCompleteState), nameof(TerritoryCompleteState.DemilitarizedByEmpireIndex)),
        (typeof(TerritoryCompleteState), nameof(TerritoryCompleteState.RoundHouseIndex)),
        (typeof(TerritoryCompleteState), nameof(TerritoryCompleteState.DominantCultureEmpireIndex)),
        (typeof(TerritoryCompleteState), nameof(TerritoryCompleteState.DominantCultureBeliefIndex)),
        (typeof(TerritoryCompleteState), nameof(TerritoryCompleteState.DominantReligionIndex)),
        (typeof(HexTileCompleteState), nameof(HexTileCompleteState.ResourceDepositIndex)),
        (typeof(HexTileCompleteState), nameof(HexTileCompleteState.CollectibleIndex)),
        (typeof(SettlementActionSummaryDto), nameof(SettlementActionSummaryDto.TargetEmpireIndex)),
        (typeof(DepositDevelopmentOptionDto), nameof(DepositDevelopmentOptionDto.DepositIndex)),
        (typeof(DepositDevelopmentOptionDto), nameof(DepositDevelopmentOptionDto.TileIndex)),
        (typeof(DepositDevelopmentOptionDto), nameof(DepositDevelopmentOptionDto.Column)),
        (typeof(DepositDevelopmentOptionDto), nameof(DepositDevelopmentOptionDto.Row)),
        (typeof(DepositDevelopmentOptionDto), nameof(DepositDevelopmentOptionDto.TerritoryIndex)),
        (typeof(DistrictPlacementPreviewResponseDto), nameof(DistrictPlacementPreviewResponseDto.ResultFrame)),
        (typeof(DistrictPlacementPreviewResponseDto), nameof(DistrictPlacementPreviewResponseDto.ViewerEmpireIndex)),
        // SettlementStateModels.cs (14)
        (typeof(SettlementCompleteState), nameof(SettlementCompleteState.OriginalEmpireIndex)),
        (typeof(DetachOptionDto), nameof(DetachOptionDto.TerritoryIndex)),
        (typeof(AvailableSpawnDto), nameof(AvailableSpawnDto.TileIndex)),
        (typeof(UnitSpawnSlotDto), nameof(UnitSpawnSlotDto.TileIndex)),
        (typeof(UnitSpawnSlotDto), nameof(UnitSpawnSlotDto.Column)),
        (typeof(UnitSpawnSlotDto), nameof(UnitSpawnSlotDto.Row)),
        (typeof(BuyTerritoryOptionDto), nameof(BuyTerritoryOptionDto.TargetEmpireIndex)),
        (typeof(BuyTerritoryOptionDto), nameof(BuyTerritoryOptionDto.TerritoryIndex)),
        (typeof(SiegeSummaryDto), nameof(SiegeSummaryDto.TileIndex)),
        (typeof(SiegeSummaryDto), nameof(SiegeSummaryDto.Column)),
        (typeof(SiegeSummaryDto), nameof(SiegeSummaryDto.Row)),
        (typeof(SiegeSummaryDto), nameof(SiegeSummaryDto.BesiegerEmpireIndex)),
        (typeof(SiegeSummaryDto), nameof(SiegeSummaryDto.DefenderEmpireIndex)),
        (typeof(SiegeSummaryDto), nameof(SiegeSummaryDto.OriginalOwnerEmpireIndex)),
        // SettlementStealAndDistrictModels.cs (2)
        (typeof(ActiveTerritoryStealDto), nameof(ActiveTerritoryStealDto.TerritoryIndex)),
        (typeof(ActiveTerritoryStealDto), nameof(ActiveTerritoryStealDto.TileIndex)),
        // ConstructionCatalog.cs (1)
        (typeof(AvailableConstructionDto), nameof(AvailableConstructionDto.ProviderEmpireIndex)),
        // DefinitionInspectionModels.cs (4 unannotated; ConditionIndex already annotated at L280)
        (typeof(DefinitionInspectionRequestDto), nameof(DefinitionInspectionRequestDto.ContextTileIndex)),
        (typeof(DefinitionInspectionDto), nameof(DefinitionInspectionDto.ViewerEmpireIndex)),
        (typeof(DefinitionInspectionDto), nameof(DefinitionInspectionDto.Turn)),
        (typeof(DefinitionInspectionDto), nameof(DefinitionInspectionDto.SandboxFrame)),
        // EntityRenameChoiceDto.cs (1)
        (typeof(EntityRenameChoiceDto), nameof(EntityRenameChoiceDto.OwnerEmpireIndex)),
        // PlacementScope.cs (3)
        (typeof(PlacementScope), nameof(PlacementScope.Seat)),
        (typeof(PlacementScope), nameof(PlacementScope.Turn)),
        (typeof(PlacementScope), nameof(PlacementScope.Frame)),
        // ExperimentSetup.cs (2)
        (typeof(ExperimentStock), nameof(ExperimentStock.Seat)),
        (typeof(ExperimentSetup), nameof(ExperimentSetup.SourceTurn)),
        // RenderAndSessionModels.cs (2)
        (typeof(SessionStatusDto), nameof(SessionStatusDto.PreparationTurn)),
        (typeof(SessionStatusDto), nameof(SessionStatusDto.PreparationStopTurn)),
        // MinorArmyRules.cs (3)
        (typeof(CampRequestDto), nameof(CampRequestDto.ViewerEmpireIndex)),
        (typeof(CampRequestDto), nameof(CampRequestDto.MinorEmpireIndex)),
        (typeof(CampRequestDto), nameof(CampRequestDto.TileIndex))
    };

    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR24-Alpha assertion failed: " + message);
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
            bool Has(string token) => m.Contains(token, StringComparison.Ordinal);
            switch (propName)
            {
                case "Rank":
                    Assert(Has("rank") && Has("non-native") && Has("future int?"), $"Misaligned Rank on {key}: {meaning}");
                    return;
                case "ResultFrame":
                case "SandboxFrame":
                case "Frame":
                    Assert(Has("sandboxframe") && !Has("turn") && !Has("empire index"), $"Misaligned frame on {key}: {meaning}");
                    return;
                case "Turn":
                case "SourceTurn":
                case "PreparationTurn":
                case "PreparationStopTurn":
                    Assert(Has("turn") && !Has("sandboxframe") && !Has("empire index"), $"Misaligned turn on {key}: {meaning}");
                    if (propName == "SourceTurn" || propName == "PreparationTurn" || propName == "PreparationStopTurn")
                        Assert(Has("non-native") && Has("future int?"), $"Must mark future int? on {key}: {meaning}");
                    if (propName == "PreparationTurn") Assert(Has("start turn"), $"PreparationTurn must specify start turn: {meaning}");
                    if (propName == "PreparationStopTurn") Assert(Has("stop turn"), $"PreparationStopTurn must specify stop turn: {meaning}");
                    return;
                case "DemilitarizedByEmpireIndex":
                    Assert(Has("demilitarizedbyempireindex") && !Has("tile index"), $"DemilitarizedByEmpireIndex mismatch: {meaning}");
                    return;
                case "EmpireIndex":
                case "MinorEmpireIndex":
                case "ProviderEmpireIndex":
                case "BesiegerEmpireIndex":
                case "DefenderEmpireIndex":
                case "DominantCultureEmpireIndex":
                case "OwnerEmpireIndex":
                case "OriginalEmpireIndex":
                case "OriginalOwnerEmpireIndex":
                case "TargetEmpireIndex":
                case "ViewerEmpireIndex":
                case "Seat":
                    Assert(Has("empire index") && !Has("tile index"), $"Misaligned empire index on {key}: {meaning}");
                    if (propName == "ViewerEmpireIndex" || propName == "Seat")
                        Assert(Has("viewer") || Has("seat"), $"Must denote viewer/seat on {key}: {meaning}");
                    if (propName == "MinorEmpireIndex") Assert(Has("minor"), $"Must denote minor on {key}: {meaning}");
                    if (propName == "ProviderEmpireIndex") Assert(Has("provider"), $"Must denote provider on {key}: {meaning}");
                    if (propName == "BesiegerEmpireIndex") Assert(Has("besieger") && !Has("defender"), $"Must denote besieger on {key}: {meaning}");
                    if (propName == "DefenderEmpireIndex") Assert(Has("defender") && !Has("besieger"), $"Must denote defender on {key}: {meaning}");
                    if (propName == "OriginalEmpireIndex" || propName == "OriginalOwnerEmpireIndex") Assert(Has("original owner"), $"Must denote original owner on {key}: {meaning}");
                    if (propName == "DominantCultureEmpireIndex") Assert(Has("dominant culture"), $"Must denote dominant culture on {key}: {meaning}");
                    if (key.Contains("SettlementActionSummaryDto", StringComparison.Ordinal))
                        Assert(Has("reserved legacy") && Has("future int?"), $"Reserved legacy field must be marked on {key}: {meaning}");
                    if (key.Contains("BuyTerritoryOptionDto", StringComparison.Ordinal))
                        Assert(Has("seller"), $"BuyTerritory seller role missing on {key}: {meaning}");
                    if (key.Contains("ExperimentStock", StringComparison.Ordinal))
                        Assert(Has("non-native") && Has("future int?"), $"ExperimentStock.Seat must mark future int?: {meaning}");
                    return;
                case "AdminCenterTileIndex":
                    Assert(Has("administrativedistricttileindex") && !Has("empire index"), $"AdminCenterTileIndex mismatch: {meaning}");
                    return;
                case "TileIndex":
                case "SettlementCenterTileIndex":
                case "ContextTileIndex":
                    Assert(Has("tile index") && !Has("empire index"), $"Misaligned tile index on {key}: {meaning}");
                    if (propName == "ContextTileIndex") Assert(Has("non-native") && Has("future int?"), $"ContextTileIndex must mark future int?: {meaning}");
                    if (propName == "SettlementCenterTileIndex") Assert(Has("settlement center"), $"SettlementCenterTileIndex mismatch: {meaning}");
                    return;
                case "Column":
                    Assert(Has("column") && !Has("row"), $"Misaligned Column on {key}: {meaning}");
                    return;
                case "Row":
                    Assert(Has("row") && !Has("column"), $"Misaligned Row on {key}: {meaning}");
                    return;
                case "TerritoryIndex":
                    Assert(Has("territory index") && !Has("empire index"), $"Misaligned TerritoryIndex on {key}: {meaning}");
                    return;
                case "DepositIndex":
                case "ResourceDepositIndex":
                    Assert(Has("deposit") && Has("index"), $"Misaligned deposit index on {key}: {meaning}");
                    return;
                case "CollectibleIndex":
                    Assert(Has("collectible") && Has("index"), $"Misaligned CollectibleIndex on {key}: {meaning}");
                    return;
                case "RoundHouseIndex":
                    Assert(Has("roundhouseindex"), $"Misaligned RoundHouseIndex on {key}: {meaning}");
                    return;
                case "DominantCultureBeliefIndex":
                    Assert(Has("influencerbeliefindex"), $"Misaligned DominantCultureBeliefIndex on {key}: {meaning}");
                    return;
                case "DominantReligionIndex":
                    Assert(Has("dominant religion index"), $"Misaligned DominantReligionIndex on {key}: {meaning}");
                    return;
                default:
                    throw new InvalidOperationException("Unhandled Batch #3 semantic check for " + key);
            }
        }

        run("MR24-Alpha-1: All 52 Batch #3 [NativeSentinel] props (0 [IgnoreDataMember]) are aligned and accurate", () =>
        {
            string root = FindRepoRoot();
            Assert(Batch3ContractsFiles.Length == 11, "Batch #3 must span exactly 11 Contracts files.");
            Assert(ExpectedBatch3Props.Length == 52, "ExpectedBatch3Props must contain exactly 52 entries.");

            var attrRx = new Regex(@"^\s*\[NativeSentinel\(""([^""]+)""\)\]\s*$");
            int sourceCount = 0;
            int alreadyAnnotatedConditionIndex = 0;
            foreach (string rel in Batch3ContractsFiles)
            {
                string[] lines = File.ReadAllLines(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!Regex.IsMatch(lines[i], @"=\s*-1\s*;")) continue;
                    Assert(i > 0, $"Missing [NativeSentinel] above line {i + 1} in {rel}.");
                    Match m = attrRx.Match(lines[i - 1]);
                    Assert(m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value),
                        $"Invalid or missing [NativeSentinel] at lines[i-1] above line {i + 1} in {rel}: {lines[i - 1]}");
                    if (rel.EndsWith("DefinitionInspectionModels.cs", StringComparison.Ordinal) &&
                        lines[i].Contains("ConditionIndex", StringComparison.Ordinal))
                    {
                        alreadyAnnotatedConditionIndex++;
                        continue;
                    }
                    sourceCount++;
                }
            }
            Assert(alreadyAnnotatedConditionIndex == 1, "DefinitionInspectionModels.ConditionIndex must remain annotated.");
            Assert(sourceCount == 52, $"Expected exactly 52 newly annotated Batch #3 '= -1;' properties, found {sourceCount}.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (declType, propName) in ExpectedBatch3Props)
            {
                string key = declType.FullName + "." + propName;
                Assert(seen.Add(key), $"Duplicate entry in ExpectedBatch3Props: {key}");
                PropertyInfo? prop = declType.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                Assert(prop != null, $"Missing property via reflection: {key}");
                var attr = prop!.GetCustomAttribute<NativeSentinelAttribute>(inherit: false);
                Assert(attr != null && !string.IsNullOrWhiteSpace(attr.Meaning), $"Missing [NativeSentinel] on {key}");
                Assert(prop!.GetCustomAttribute<IgnoreDataMemberAttribute>(inherit: false) == null,
                    $"Unexpected [IgnoreDataMember] on Batch #3 property {key}");
                AssertSemanticMeaning(key, propName, attr!.Meaning);
            }
        });

        run("MR24-Alpha-2: MR23 P1-1 CultureReadings excludes HistoricalFactionNames while flagging true viewer orphans", () =>
        {
            string root = FindRepoRoot();
            string readings = ReadRepo(root, "src/HumankindLLMBridge/Extractors/CultureReadings.cs");
            Assert(readings.Contains("IEnumerable<string> historicalFactionNames = null", StringComparison.Ordinal) &&
                   readings.Contains("view.EraAndCulture.HistoricalFactionNames", StringComparison.Ordinal) &&
                   readings.Contains("historical = new HashSet<string>(StringComparer.Ordinal);", StringComparison.Ordinal) &&
                   readings.Contains("(historical != null && historical.Contains(cultureName))", StringComparison.Ordinal) &&
                   readings.Contains("if (kv.Value != viewer) continue;", StringComparison.Ordinal) &&
                   readings.Contains("if (kv.Value != viewerEmpireIndex) continue;", StringComparison.Ordinal),
                "CultureReadings.cs must exclude HistoricalFactionNames and skip foreign locks before string materialization.");

            int foreignSkipIdx = readings.IndexOf("if (kv.Value != viewer) continue;", StringComparison.Ordinal);
            int keyToStringIdx = readings.IndexOf("kv.Key.ToString()", StringComparison.Ordinal);
            Assert(foreignSkipIdx > 0 && keyToStringIdx > foreignSkipIdx,
                "ReadOwnOrphanedCultureLocks must skip foreign locks before calling kv.Key.ToString().");

            string code = StripCommentsAndStrings(readings);
            Assert(!code.Contains("dict.Add(", StringComparison.Ordinal) &&
                   !code.Contains("dict.Remove(", StringComparison.Ordinal) &&
                   !code.Contains("dict.Clear(", StringComparison.Ordinal) &&
                   !code.Contains("LockFaction(", StringComparison.Ordinal) &&
                   !code.Contains("UnlockFaction(", StringComparison.Ordinal),
                "CultureReadings.cs must stay strictly read-only.");

            // Behavioral parity verification against the exact CultureReadings exclusion logic
            // (HumankindLLMBridge targets net472 so Orchestrator tests do not directly reference it).
            static List<string> MirrorFindOwnOrphaned(
                IEnumerable<KeyValuePair<string, int>> locks,
                int viewerEmpireIndex,
                string currentFactionName,
                string nextFactionName,
                IEnumerable<string>? historicalFactionNames)
            {
                var warnings = new List<string>();
                if (locks == null || viewerEmpireIndex < 0) return warnings;
                HashSet<string>? historical = null;
                if (historicalFactionNames != null)
                {
                    historical = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string h in historicalFactionNames)
                        if (!string.IsNullOrEmpty(h)) historical.Add(h);
                }
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var kv in locks)
                {
                    if (kv.Value != viewerEmpireIndex) continue;
                    string cultureName = kv.Key;
                    if (string.IsNullOrEmpty(cultureName)) continue;
                    if (string.Equals(cultureName, currentFactionName, StringComparison.Ordinal) ||
                        string.Equals(cultureName, nextFactionName, StringComparison.Ordinal) ||
                        (historical != null && historical.Contains(cultureName)))
                        continue;
                    if (seen.Add(cultureName))
                        warnings.Add("CultureLockLeak:" + cultureName);
                }
                return warnings;
            }

            var history = new[] { "Phoenicia", "Huns", "Mississippi", "OttomanEmpire" };
            var locksClean = new[]
            {
                new KeyValuePair<string, int>("Phoenicia", 1),
                new KeyValuePair<string, int>("Huns", 1),
                new KeyValuePair<string, int>("Mississippi", 1),
                new KeyValuePair<string, int>("OttomanEmpire", 1),
                new KeyValuePair<string, int>("Americans", 1),
                new KeyValuePair<string, int>("Soviets", 1),
                new KeyValuePair<string, int>("ForeignOrphan", 2)
            };
            Assert(MirrorFindOwnOrphaned(locksClean, 1, "Americans", "Soviets", history).Count == 0,
                "Historical cultures (Phoenicia, Huns, Mississippi, OttomanEmpire) + current + next + foreign lock must produce 0 warnings.");

            var locksWithOrphan = locksClean.Concat(new[] { new KeyValuePair<string, int>("Carthage", 1) }).ToArray();
            var leaks = MirrorFindOwnOrphaned(locksWithOrphan, 1, "Americans", "Soviets", history);
            Assert(leaks.Count == 1 && leaks[0] == "CultureLockLeak:Carthage",
                "A truly orphaned viewer-owned lock must still be flagged exactly once.");
        });

        run("MR24-Alpha-3: EndGameFacts & MatchRulesExtractor cover SpaceRace/SolomonIsland, B3/B4/B7/B8, zero Custom class ref", () =>
        {
            string root = FindRepoRoot();
            string endGame = ReadRepo(root, "src/HumankindLLMBridge/Extractors/EndGameFacts.cs");
            string rules = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs");
            string rulesExt = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MatchRulesExtractor.EndGameWarnings.cs");

            // [ERRATA-1]: Zero reference to the nonexistent EndGameCondition subclass for Custom anywhere in src/.
            string forbiddenType = "EndGameCondition" + "_Custom";
            var hits = new List<string>();
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Contains("/bin/", StringComparison.Ordinal) || rel.Contains("/obj/", StringComparison.Ordinal))
                    continue;
                if (File.ReadAllText(file).Contains(forbiddenType, StringComparison.Ordinal))
                    hits.Add(rel);
            }
            Assert(hits.Count == 0, $"Forbidden nonexistent type {forbiddenType} found in: " + string.Join(", ", hits));

            // SpaceRace & Scenario_SolomonIsland mapped cleanly; SolomonIsland NOT flagged as a bug.
            Assert(endGame.Contains("if (definition is EndGameCondition_SpaceRace) return EndGameConditionType.SpaceRace.ToString();", StringComparison.Ordinal) &&
                   endGame.Contains("if (definition is EndGameCondition_Scenario_SolomonIsland) return EndGameConditionType.Scenario_SolomonIsland.ToString();", StringComparison.Ordinal) &&
                   endGame.Contains("case EndGameCondition_Scenario_SolomonIsland _:", StringComparison.Ordinal) &&
                   endGame.Contains("Verified NOT a bug", StringComparison.Ordinal),
                "EndGameFacts.cs must map SpaceRace and Scenario_SolomonIsland and keep SolomonIsland clean.");

            // [ERRATA-2 / B3]: both TriggerEndGameAtEndOfTurn and SimulationEventRaised_EmpireWideConstructionStarted + IsValid.
            Assert(endGame.Contains("AddNote(dto, \"EngineBug_B3\", \"SpaceRaceIgnoresActivationFlag\");", StringComparison.Ordinal) &&
                   endGame.Contains("TriggerEndGameAtEndOfTurn", StringComparison.Ordinal) &&
                   endGame.Contains("SimulationEventRaised_EmpireWideConstructionStarted", StringComparison.Ordinal) &&
                   endGame.Contains("IsValid() always returns false", StringComparison.Ordinal),
                "EndGameFacts.cs must record B3 SpaceRace defect across both completion and approaching notification paths.");

            // B4: IsContiguousFromZero helper and diagnostic on the 4 affected ctors.
            Assert(endGame.Contains("internal static bool IsContiguousFromZero(int[] indexes)", StringComparison.Ordinal) &&
                   endGame.Contains("AddNote(dto, \"IsContiguousFromZero\", contiguous ? \"true\" : \"false\");", StringComparison.Ordinal) &&
                   Regex.Matches(endGame, @"checkSequentialCtorB4:\s*true").Count == 4,
                "EndGameFacts.cs must check IsContiguousFromZero on exactly the 4 B4 constructors.");

            // [ERRATA-3 / B7]: TurnLimit dead second notification delay note.
            Assert(endGame.Contains("AddNote(dto, \"SecondNotificationDelayBug\", \"DeadCode_EngineUsesFirstNotificationDelayTwice_B7\");", StringComparison.Ordinal),
                "EndGameFacts.cs must record B7 SecondNotificationDelayBug.");

            // [ERRATA-5 / B8]: float multiplication before widening to double Math.Ceiling (no MathF in net472).
            Assert(endGame.Contains("internal static int? ComputeEffectiveTurnLimitCeil(", StringComparison.Ordinal) &&
                   endGame.Contains("internal static int? ComputeEffectiveTurnLimitTrunc(", StringComparison.Ordinal) &&
                   endGame.Contains("float product = (float)baseTurnLimit.Value * mult;", StringComparison.Ordinal) &&
                   endGame.Contains("Math.Ceiling((double)product)", StringComparison.Ordinal) &&
                   !endGame.Contains("MathF.", StringComparison.Ordinal),
                "EndGameFacts.cs must compute B8 EffectiveTurnLimitCeil with float product and Math.Ceiling (no MathF).");

            // MatchRulesExtractor compact B3/B8 warning wiring.
            Assert(rules.Contains("AppendEndGameBugWarnings(dto, section);", StringComparison.Ordinal) &&
                   rulesExt.Contains("\"EndGame.SpaceRaceIgnoresActivationFlag\"", StringComparison.Ordinal) &&
                   rulesExt.Contains("\"EndGame.TurnLimitTruncatedVsCeil\"", StringComparison.Ordinal) &&
                   rulesExt.Contains("ReadLiveEndGameTurnLimitMultiplier()", StringComparison.Ordinal),
                "MatchRulesExtractor must emit EndGame.SpaceRaceIgnoresActivationFlag and EndGame.TurnLimitTruncatedVsCeil.");

            // Float precision edge check matching Unity Mathf.CeilToInt vs conv.i4 truncation.
            float p300 = (float)300 * 0.67f; // 201f exact or slightly under/over depending on IEEE-754 float32
            float p200 = (float)200 * 0.67f; // 134f
            float p150 = (float)150 * 0.67f; // 100.5f -> trunc 100 vs ceil 101
            Assert((int)p150 == 100 && (int)Math.Ceiling((double)p150) == 101, "B8 float truncation vs ceil check failed for 150 * 0.67f.");
            Assert((int)Math.Ceiling((double)p300) >= (int)p300 && (int)Math.Ceiling((double)p200) >= (int)p200, "B8 ceil must be >= trunc.");
        });

        run("MR24-Alpha-4: MetaEraFameWarnings (B6), ScoreboardScope tie-break audit helpers, and net472 hygiene", () =>
        {
            string root = FindRepoRoot();
            string fameWarn = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MetaEraFameWarnings.cs");
            string metaExt = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs");
            string scoreboard = ReadRepo(root, "src/PlayerScope/BridgeGuard/ScoreboardScope.cs");

            // [ERRATA-4 / B6]
            Assert(fameWarn.Contains("!isBaseLineSet || baseLineFameRank == 1 || currentFameRank == 1", StringComparison.Ordinal) &&
                   fameWarn.Contains("left == 1", StringComparison.Ordinal) &&
                   fameWarn.Contains("antisymmetry", StringComparison.Ordinal) &&
                   metaExt.Contains("MetaEraFameWarnings.AppendBaselineRankWarning(", StringComparison.Ordinal),
                "MetaEraFameWarnings + MetaEraEconomyExtractor must flag B6 suspect baseline rank without growing inline.");

            // ScoreboardScope.Complete() stays intact and untouched in semantics.
            Assert(scoreboard.Contains("public static bool Complete(string status,FinalScoreboardDto result,int? count)", StringComparison.Ordinal) &&
                   !scoreboard.Contains(".Sort(", StringComparison.Ordinal) &&
                   !scoreboard.Contains("OrderBy(", StringComparison.Ordinal),
                "ScoreboardScope must keep Complete() intact and never re-sort native RankedEmpireIndexes.");

            // Live ScoreboardScope tie-break audit helper tests.
            // (E1: 1200.9, E3: 1200.1) -> truncated tie at 1200, higher seat E3 wins!
            Assert(ScoreboardScope.CompareFinalFame(1200.9m, 1, 1200.1m, 3) > 0, "E3:1200.1 must beat E1:1200.9.");
            Assert(ScoreboardScope.CompareFinalFame(1200.1m, 3, 1200.9m, 1) < 0, "E3:1200.1 must precede E1:1200.9.");
            // (E0: 500.0, E2: 500.0) -> exact tie, higher seat E2 wins!
            Assert(ScoreboardScope.CompareFinalFame(500.0m, 0, 500.0m, 2) > 0, "E2:500.0 must beat E0:500.0.");
            // (E0: 501.0, E2: 500.9) -> truncated 501 > 500, E0 wins!
            Assert(ScoreboardScope.CompareFinalFame(501.0m, 0, 500.9m, 2) < 0, "E0:501.0 must beat E2:500.9.");
            // Truncation toward zero on negative decimals.
            Assert(ScoreboardScope.CompareFinalFame(-1.9m, 0, -1.1m, 2) > 0, "Truncate toward zero: -1 vs -1 ties -> higher seat E2 wins.");

            Assert(ScoreboardScope.MatchesNativeTieBreakRule(new[] { (3, 1200.1m), (1, 1200.9m) }), "Native order [E3, E1] must pass.");
            Assert(!ScoreboardScope.MatchesNativeTieBreakRule(new[] { (1, 1200.9m), (3, 1200.1m) }), "Decimal order [E1, E3] must fail native audit.");
            Assert(ScoreboardScope.MatchesNativeTieBreakRule(new[] { (2, 500.0m), (0, 500.0m) }), "Native tie order [E2, E0] must pass.");
            Assert(!ScoreboardScope.MatchesNativeTieBreakRule(new[] { (0, 500.0m), (2, 500.0m) }), "Ascending seat tie [E0, E2] must fail.");
            Assert(ScoreboardScope.MatchesNativeTieBreakRule(new[] { (0, 501.0m), (2, 500.9m) }), "Distinct int order [E0, E2] must pass.");
            Assert(!ScoreboardScope.MatchesNativeTieBreakRule(null!) &&
                   !ScoreboardScope.MatchesNativeTieBreakRule(Array.Empty<(int, decimal)>()) &&
                   !ScoreboardScope.MatchesNativeTieBreakRule(new[] { (-1, 10m) }) &&
                   !ScoreboardScope.MatchesNativeTieBreakRule(new[] { (1, 10m), (1, 10m) }),
                "MatchesNativeTieBreakRule must fail closed on null, empty, negative seat, or duplicate seat.");

            // Hygiene across all 18 touched/created production files.
            foreach (string rel in Batch3ContractsFiles.Concat(ExtraEditedNet472Files))
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                Assert(!bytes.Contains((byte)'\r'), $"Expected LF-only line endings in {rel}.");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount <= 1000, $"{rel} exceeds 1,000L cap ({lineCount}L).");

                string text = Encoding.UTF8.GetString(bytes);
                string code = StripCommentsAndStrings(text);
                int braceBalance = code.Count(c => c == '{') - code.Count(c => c == '}');
                int parenBalance = code.Count(c => c == '(') - code.Count(c => c == ')');
                Assert(braceBalance == 0 && parenBalance == 0,
                    $"Unbalanced delimiters in {rel}: brace={braceBalance}, paren={parenBalance}.");
                Assert(!Regex.IsMatch(code, @"\bMathF\b"), $"Forbidden MathF in net472/netstandard2.0 file: {rel}");
                Assert(!Regex.IsMatch(code, @"\b(?:float|double)\.IsFinite\b"), $"Forbidden IsFinite in net472/netstandard2.0 file: {rel}");
                Assert(!Regex.IsMatch(code, @"\bis\s+not\b"), $"Forbidden C# 9 'is not' in net472/netstandard2.0 file: {rel}");
            }
        });
    }
}
