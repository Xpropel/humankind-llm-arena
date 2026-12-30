using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-25 Alpha verification suite (FINAL [NativeSentinel] Batch #4, 50 -&gt; 0):
/// 1) All 50 Batch #4 [NativeSentinel] properties across 8 Contracts files (0 [IgnoreDataMember] traps,
///    lines[i - 1] placement, reflection + semantic keyword/role alignment, zero copy-paste shift).
/// 2) Exhaustive scan across ALL src/HumankindArena.Contracts/*.cs confirming 0 unannotated '= -1;'
///    property declarations (279 total annotated incl. nullable ConditionIndex, 278 non-nullable int).
/// 3) scripts/Build-Arena.ps1 enforces '--mode strict --include-dto-sentinels' (Python AST retired in SR-25).
/// 4) All 8 Batch #4 Contracts files stay &lt;= 500L, Contracts has zero PlayerScope references, and
///    all 4 non-native Bridge pre-cap count defaults explicitly document Bridge/pre-cap/future int?.
/// </summary>
public static class MR25SentinelBatch4FinalAndStrictGateTests
{
    private static readonly string[] Batch4ContractsFiles =
    {
        "src/HumankindArena.Contracts/ActionAndTurnBarrierModels.cs",
        "src/HumankindArena.Contracts/FormationMenu.cs",
        "src/HumankindArena.Contracts/MilitaryAndDiplomacyModels.cs",
        "src/HumankindArena.Contracts/MovementRange.cs",
        "src/HumankindArena.Contracts/NativeCombatPreviewModels.cs",
        "src/HumankindArena.Contracts/NativeEmpirePreviewModels.cs",
        "src/HumankindArena.Contracts/StrikePreviewRules.cs",
        "src/HumankindArena.Contracts/TacticalRules.cs"
    };

    private static readonly (Type DeclaringType, string PropertyName)[] ExpectedBatch4Props =
    {
        // ActionAndTurnBarrierModels.cs (11)
        (typeof(GameActionBatchResponse), nameof(GameActionBatchResponse.EmpireIndex)),
        (typeof(DiplomaticTelegramDto), nameof(DiplomaticTelegramDto.RecipientEmpireIndex)),
        (typeof(SendTelegramRequest), nameof(SendTelegramRequest.SenderEmpireIndex)),
        (typeof(EmpireMemoryScratchpadDto), nameof(EmpireMemoryScratchpadDto.EmpireIndex)),
        (typeof(RoutePreviewRequestDto), nameof(RoutePreviewRequestDto.ExpectedOriginTileIndex)),
        (typeof(RoutePreviewRequestDto), nameof(RoutePreviewRequestDto.TargetTileIndex)),
        (typeof(RoutePreviewResponseDto), nameof(RoutePreviewResponseDto.ViewerEmpireIndex)),
        (typeof(RoutePreviewResponseDto), nameof(RoutePreviewResponseDto.OriginTileIndex)),
        (typeof(RoutePreviewResponseDto), nameof(RoutePreviewResponseDto.TargetTileIndex)),
        (typeof(RoutePreviewResponseDto), nameof(RoutePreviewResponseDto.UnexploredBoundaryTileIndex)),
        (typeof(RouteStepDto), nameof(RouteStepDto.TileIndex)),
        // FormationMenu.cs (5)
        (typeof(FormationSelection), nameof(FormationSelection.Turn)),
        (typeof(FormationSelection), nameof(FormationSelection.Viewer)),
        (typeof(FormationSelection), nameof(FormationSelection.FromFrame)),
        (typeof(FormationSelection), nameof(FormationSelection.Tile)),
        (typeof(FormationMenu), nameof(FormationMenu.Frame)),
        // MilitaryAndDiplomacyModels.cs (11)
        (typeof(MilitaryCompleteState), nameof(MilitaryCompleteState.OwnArmiesTotalCount)),
        (typeof(MilitaryCompleteState), nameof(MilitaryCompleteState.VisibleForeignArmiesTotalCount)),
        (typeof(MilitaryCompleteState), nameof(MilitaryCompleteState.ForeignArmyUnitsTotalCount)),
        (typeof(ArmyCompleteState), nameof(ArmyCompleteState.UnitsTotalCount)),
        (typeof(DiplomacyCompleteState), nameof(DiplomacyCompleteState.LiegeEmpireIndex)),
        (typeof(DiplomacyCompleteState), nameof(DiplomacyCompleteState.GrievanceViewerEmpireIndex)),
        (typeof(MajorDiplomaticRelationDto), nameof(MajorDiplomaticRelationDto.WarStartingTurn)),
        (typeof(MajorDiplomaticRelationDto), nameof(MajorDiplomaticRelationDto.WarInitiatorEmpireIndex)),
        (typeof(InternationalVoteStateDto), nameof(InternationalVoteStateDto.ViewerEmpireIndex)),
        (typeof(InternationalVoteStateDto), nameof(InternationalVoteStateDto.NextSessionLeaderEmpireIndex)),
        (typeof(InternationalVoteStateDto), nameof(InternationalVoteStateDto.NextSessionTurnBegin)),
        // MovementRange.cs (4)
        (typeof(MovementSelection), nameof(MovementSelection.Viewer)),
        (typeof(MovementSelection), nameof(MovementSelection.Turn)),
        (typeof(MovementSelection), nameof(MovementSelection.Origin)),
        (typeof(MovementRange), nameof(MovementRange.SandboxFrame)),
        // NativeCombatPreviewModels.cs (2)
        (typeof(NativeCombatQueryRequest), nameof(NativeCombatQueryRequest.Viewer)),
        (typeof(NativeCombatQueryRequest), nameof(NativeCombatQueryRequest.Turn)),
        // NativeEmpirePreviewModels.cs (2)
        (typeof(NativeEmpireQueryRequest), nameof(NativeEmpireQueryRequest.Viewer)),
        (typeof(NativeEmpireQueryRequest), nameof(NativeEmpireQueryRequest.Turn)),
        // StrikePreviewRules.cs (6)
        (typeof(VisibleStrikeSite), nameof(VisibleStrikeSite.TileIndex)),
        (typeof(StrikeSelection), nameof(StrikeSelection.Turn)),
        (typeof(StrikeSelection), nameof(StrikeSelection.Viewer)),
        (typeof(StrikeSelection), nameof(StrikeSelection.From)),
        (typeof(StrikeSelection), nameof(StrikeSelection.Tile)),
        (typeof(StrikeAnswer), nameof(StrikeAnswer.SandboxFrame)),
        // TacticalRules.cs (9)
        (typeof(BattleCellRequest), nameof(BattleCellRequest.Viewer)),
        (typeof(BattleCellRequest), nameof(BattleCellRequest.Turn)),
        (typeof(BattleCellRequest), nameof(BattleCellRequest.BattleTurn)),
        (typeof(BattleCellRequest), nameof(BattleCellRequest.Round)),
        (typeof(BattleCellRequest), nameof(BattleCellRequest.From)),
        (typeof(BattleCellRequest), nameof(BattleCellRequest.To)),
        (typeof(BattleCellResult), nameof(BattleCellResult.SandboxFrame)),
        (typeof(BattleTargetHighlights), nameof(BattleTargetHighlights.OriginTileIndex)),
        (typeof(BattleExchangeForecast), nameof(BattleExchangeForecast.ContactTile))
    };

    private static readonly (Type DeclaringType, string PropertyName)[] BridgePreCapCountProps =
    {
        (typeof(MilitaryCompleteState), nameof(MilitaryCompleteState.OwnArmiesTotalCount)),
        (typeof(MilitaryCompleteState), nameof(MilitaryCompleteState.VisibleForeignArmiesTotalCount)),
        (typeof(MilitaryCompleteState), nameof(MilitaryCompleteState.ForeignArmyUnitsTotalCount)),
        (typeof(ArmyCompleteState), nameof(ArmyCompleteState.UnitsTotalCount))
    };

    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR25-Alpha assertion failed: " + message);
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

        static void AssertSemanticMeaning(string key, string propName, string meaning)
        {
            string m = meaning.ToLowerInvariant();
            bool Has(string token) => m.Contains(token, StringComparison.Ordinal);
            switch (propName)
            {
                case "OwnArmiesTotalCount":
                case "VisibleForeignArmiesTotalCount":
                case "ForeignArmyUnitsTotalCount":
                case "UnitsTotalCount":
                    Assert(Has("non-native") && Has("bridge") && Has("pre-cap") && Has("future int?"),
                        $"Bridge pre-cap count must be explicitly documented on {key}: {meaning}");
                    return;
                case "SandboxFrame":
                    Assert(Has("sandboxframe") && Has("frame") && !Has("turn") && !Has("empire index"),
                        $"Misaligned SandboxFrame on {key}: {meaning}");
                    return;
                case "FromFrame":
                case "Frame":
                    Assert(Has("frame") && !Has("turn") && !Has("empire index"),
                        $"Misaligned frame on {key}: {meaning}");
                    return;
                case "Turn":
                    Assert(Has("turn") && !Has("frame") && !Has("empire index") && !Has("tile index"),
                        $"Misaligned Turn on {key}: {meaning}");
                    return;
                case "BattleTurn":
                    Assert(Has("battle turn") && !Has("frame") && !Has("empire index"),
                        $"Misaligned BattleTurn on {key}: {meaning}");
                    return;
                case "Round":
                    Assert(Has("round") && !Has("frame") && !Has("empire index"),
                        $"Misaligned Round on {key}: {meaning}");
                    return;
                case "WarStartingTurn":
                    Assert(Has("war starting turn") && !Has("initiator") && !Has("empire index"),
                        $"Misaligned WarStartingTurn on {key}: {meaning}");
                    return;
                case "NextSessionTurnBegin":
                    Assert(Has("next congress session") && Has("turn") && !Has("leader"),
                        $"Misaligned NextSessionTurnBegin on {key}: {meaning}");
                    return;
                case "EmpireIndex":
                    Assert(Has("empire index") && !Has("tile index") && !Has("frame"),
                        $"Misaligned EmpireIndex on {key}: {meaning}");
                    if (key.Contains("GameActionBatchResponse", StringComparison.Ordinal))
                        Assert(Has("actor"), $"GameActionBatchResponse.EmpireIndex must denote actor: {meaning}");
                    if (key.Contains("EmpireMemoryScratchpadDto", StringComparison.Ordinal))
                        Assert(Has("scratchpad") && Has("owner"), $"EmpireMemoryScratchpadDto.EmpireIndex must denote scratchpad owner: {meaning}");
                    return;
                case "RecipientEmpireIndex":
                    Assert(Has("recipient") && Has("empire index") && Has("broadcast") && !Has("sender"),
                        $"Misaligned RecipientEmpireIndex on {key}: {meaning}");
                    return;
                case "SenderEmpireIndex":
                    Assert(Has("sender") && Has("empire index") && !Has("recipient"),
                        $"Misaligned SenderEmpireIndex on {key}: {meaning}");
                    return;
                case "ViewerEmpireIndex":
                case "Viewer":
                case "GrievanceViewerEmpireIndex":
                    Assert(Has("viewer") && Has("empire index") && !Has("tile index") && !Has("frame"),
                        $"Misaligned viewer empire index on {key}: {meaning}");
                    if (propName == "GrievanceViewerEmpireIndex")
                        Assert(Has("grievance"), $"GrievanceViewerEmpireIndex must denote grievance: {meaning}");
                    if (key.Contains("InternationalVoteStateDto", StringComparison.Ordinal))
                        Assert(Has("congress"), $"InternationalVoteStateDto.ViewerEmpireIndex must denote congress: {meaning}");
                    return;
                case "LiegeEmpireIndex":
                    Assert(Has("liege") && Has("empire index") && !Has("tile index"),
                        $"Misaligned LiegeEmpireIndex on {key}: {meaning}");
                    return;
                case "WarInitiatorEmpireIndex":
                    Assert(Has("war initiator") && Has("empire index") && !Has("starting turn"),
                        $"Misaligned WarInitiatorEmpireIndex on {key}: {meaning}");
                    return;
                case "NextSessionLeaderEmpireIndex":
                    Assert(Has("next congress session") && Has("leader") && Has("empire index"),
                        $"Misaligned NextSessionLeaderEmpireIndex on {key}: {meaning}");
                    return;
                case "ExpectedOriginTileIndex":
                    Assert(Has("expected origin") && Has("tile index") && !Has("target"),
                        $"Misaligned ExpectedOriginTileIndex on {key}: {meaning}");
                    return;
                case "OriginTileIndex":
                case "Origin":
                case "From":
                    Assert(Has("origin") && Has("tile index") && !Has("destination") && !Has("target"),
                        $"Misaligned origin tile index on {key}: {meaning}");
                    return;
                case "TargetTileIndex":
                case "Tile":
                case "TileIndex":
                    Assert(Has("tile index") && !Has("empire index") && !Has("origin"),
                        $"Misaligned tile index on {key}: {meaning}");
                    if (propName == "TargetTileIndex")
                        Assert(Has("target"), $"TargetTileIndex must denote target: {meaning}");
                    if (key.Contains("RouteStepDto", StringComparison.Ordinal))
                        Assert(Has("route step"), $"RouteStepDto.TileIndex must denote route step: {meaning}");
                    if (key.Contains("VisibleStrikeSite", StringComparison.Ordinal))
                        Assert(Has("strike target"), $"VisibleStrikeSite.TileIndex must denote strike target: {meaning}");
                    return;
                case "UnexploredBoundaryTileIndex":
                    Assert(Has("unexplored boundary") && Has("tile index"),
                        $"Misaligned UnexploredBoundaryTileIndex on {key}: {meaning}");
                    return;
                case "To":
                    Assert(Has("destination") && Has("tile index") && !Has("origin"),
                        $"Misaligned To on {key}: {meaning}");
                    return;
                case "ContactTile":
                    Assert(Has("contact tile index") && !Has("origin"),
                        $"Misaligned ContactTile on {key}: {meaning}");
                    return;
                default:
                    throw new InvalidOperationException("Unhandled Batch #4 semantic check for " + key);
            }
        }

        run("MR25-Alpha-1: All 50 Batch #4 [NativeSentinel] props (0 [IgnoreDataMember]) are aligned and accurate", () =>
        {
            string root = FindRepoRoot();
            Assert(Batch4ContractsFiles.Length == 8, "Batch #4 must span exactly 8 Contracts files.");
            Assert(ExpectedBatch4Props.Length == 50, "ExpectedBatch4Props must contain exactly 50 entries.");

            var attrRx = new Regex(@"^\s*\[NativeSentinel\(""([^""]+)""\)\]\s*$");
            int sourceCount = 0;
            foreach (string rel in Batch4ContractsFiles)
            {
                string[] lines = File.ReadAllLines(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                for (int i = 0; i < lines.Length; i++)
                {
                    if (!Regex.IsMatch(lines[i], @"=\s*-1\s*;")) continue;
                    Assert(i > 0, $"Missing [NativeSentinel] above line {i + 1} in {rel}.");
                    Match m = attrRx.Match(lines[i - 1]);
                    Assert(m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value),
                        $"Invalid or missing [NativeSentinel] at lines[i-1] above line {i + 1} in {rel}: {lines[i - 1]}");
                    for (int k = Math.Max(0, i - 4); k < i; k++)
                    {
                        Assert(!lines[k].Contains("IgnoreDataMember", StringComparison.Ordinal),
                            $"Unexpected [IgnoreDataMember] above line {i + 1} in {rel}.");
                    }
                    sourceCount++;
                }
            }
            Assert(sourceCount == 50, $"Expected exactly 50 annotated Batch #4 '= -1;' properties, found {sourceCount}.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (declType, propName) in ExpectedBatch4Props)
            {
                string key = declType.FullName + "." + propName;
                Assert(seen.Add(key), $"Duplicate entry in ExpectedBatch4Props: {key}");
                PropertyInfo? prop = declType.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                Assert(prop != null, $"Missing property via reflection: {key}");
                Assert(prop!.PropertyType == typeof(int), $"Expected non-nullable int on {key}, found {prop!.PropertyType.FullName}");
                var attr = prop!.GetCustomAttribute<NativeSentinelAttribute>(inherit: false);
                Assert(attr != null && !string.IsNullOrWhiteSpace(attr.Meaning), $"Missing [NativeSentinel] on {key}");
                Assert(prop!.GetCustomAttribute<IgnoreDataMemberAttribute>(inherit: false) == null,
                    $"Unexpected [IgnoreDataMember] on Batch #4 property {key}");
                AssertSemanticMeaning(key, propName, attr!.Meaning);
            }
        });

        run("MR25-Alpha-2: Exhaustive Contracts scan proves 0 unannotated '= -1;' props (279 total / 278 non-nullable)", () =>
        {
            string root = FindRepoRoot();
            string contractsDir = Path.Combine(root, "src", "HumankindArena.Contracts");
            string[] csFiles = Directory.GetFiles(contractsDir, "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p, StringComparer.Ordinal)
                .ToArray();
            Assert(csFiles.Length >= 80, $"Unexpectedly low Contracts file count: {csFiles.Length}");

            var attrRx = new Regex(@"^\s*\[NativeSentinel\(""([^""]+)""\)\]\s*$");
            var negOneSemiRx = new Regex(@"=\s*-1\s*;");
            var negOneAnyRx = new Regex(@"=\s*-1\b");
            var nullablePropRx = new Regex(@"\b[A-Za-z_][A-Za-z0-9_]*\?\s+[A-Za-z_][A-Za-z0-9_]*\s*\{");

            int annotatedTotal = 0;
            int annotatedNullable = 0;
            var unannotated = new List<string>();
            var suspiciousOther = new List<string>();

            foreach (string file in csFiles)
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (negOneSemiRx.IsMatch(line))
                    {
                        Match m = i > 0 ? attrRx.Match(lines[i - 1]) : Match.Empty;
                        if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value))
                        {
                            annotatedTotal++;
                            if (nullablePropRx.IsMatch(line))
                            {
                                annotatedNullable++;
                                Assert(rel.EndsWith("DefinitionInspectionModels.cs", StringComparison.Ordinal) &&
                                       line.Contains("ConditionIndex", StringComparison.Ordinal),
                                    $"Unexpected nullable annotated '= -1;' property at {rel}:{i + 1}: {line}");
                            }
                        }
                        else
                        {
                            unannotated.Add($"{rel}:{i + 1}: {line.Trim()}");
                        }
                    }
                    else if (negOneAnyRx.IsMatch(line) && !line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                    {
                        if (line.Contains("{ get;", StringComparison.Ordinal) || line.Contains("{get;", StringComparison.Ordinal))
                            suspiciousOther.Add($"{rel}:{i + 1}: {line.Trim()}");
                    }
                }
            }

            Assert(unannotated.Count == 0, $"Found {unannotated.Count} unannotated '= -1;' properties in Contracts: {string.Join("; ", unannotated)}");
            Assert(suspiciousOther.Count == 0, $"Found unannotated property-like '= -1' declarations: {string.Join("; ", suspiciousOther)}");
            Assert(annotatedNullable == 1, $"Expected exactly 1 nullable [NativeSentinel] '= -1;' (ConditionIndex), found {annotatedNullable}.");
            Assert(annotatedTotal == 279, $"Expected exactly 279 annotated [NativeSentinel] '= -1;' properties total, found {annotatedTotal}.");
            Assert(annotatedTotal - annotatedNullable == 278, $"Expected exactly 278 non-nullable annotated properties, found {annotatedTotal - annotatedNullable}.");
        });

        run("MR25-Alpha-3: Build-Arena.ps1 enforces strict DTO sentinel gate", () =>
        {
            string root = FindRepoRoot();
            string script = ReadRepo(root, "scripts/Build-Arena.ps1");
            Assert(script.Contains("--fallback-audit", StringComparison.Ordinal),
                "Build-Arena.ps1 must invoke --fallback-audit.");
            Assert(script.Contains("FallbackAuditAllowlist.json", StringComparison.Ordinal),
                "Build-Arena.ps1 must pass FallbackAuditAllowlist.json.");
            Assert(script.Contains("--mode strict --include-dto-sentinels", StringComparison.Ordinal) &&
                   !script.Contains("--include-python", StringComparison.Ordinal),
                "Build-Arena.ps1 must enforce '--mode strict --include-dto-sentinels' without '--include-python'.");
        });

        run("MR25-Alpha-4: Batch #4 line caps, zero PlayerScope refs in Contracts, and 4 Bridge pre-cap docs", () =>
        {
            string root = FindRepoRoot();
            foreach (string rel in Batch4ContractsFiles)
            {
                string[] lines = File.ReadAllLines(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                Assert(lines.Length <= 500, $"Expected {rel} <= 500 lines, found {lines.Length}.");
            }

            string contractsDir = Path.Combine(root, "src", "HumankindArena.Contracts");
            foreach (string file in Directory.GetFiles(contractsDir, "*.cs", SearchOption.AllDirectories)
                .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) &&
                            !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)))
            {
                string content = File.ReadAllText(file);
                Assert(!content.Contains("PlayerScope", StringComparison.Ordinal),
                    $"Contracts file must not reference PlayerScope: {Path.GetRelativePath(root, file)}");
            }

            Assert(BridgePreCapCountProps.Length == 4, "Expected exactly 4 Bridge pre-cap count defaults.");
            foreach (var (declType, propName) in BridgePreCapCountProps)
            {
                PropertyInfo? prop = declType.GetProperty(propName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                Assert(prop != null, $"Missing Bridge pre-cap property: {declType.FullName}.{propName}");
                var attr = prop!.GetCustomAttribute<NativeSentinelAttribute>(inherit: false);
                Assert(attr != null, $"Missing [NativeSentinel] on {declType.FullName}.{propName}");
                string m = attr!.Meaning.ToLowerInvariant();
                Assert(m.Contains("bridge", StringComparison.Ordinal) &&
                       m.Contains("pre-cap", StringComparison.Ordinal) &&
                       m.Contains("non-native", StringComparison.Ordinal) &&
                       m.Contains("future int?", StringComparison.Ordinal),
                    $"Bridge pre-cap default documentation incomplete on {declType.FullName}.{propName}: {attr.Meaning}");
            }
        });
    }
}
