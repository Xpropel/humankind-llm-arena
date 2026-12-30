using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static partial class FallbackAudit
{
    internal const int ExitOk = 0;
    internal const int ExitUsage = 2;
    internal const int ExitFallbackViolation = 16;
    internal const int ExitAllowlistError = 17;
    internal const int ExitPythonScanError = 18;

    internal const string RegistrySchemaVersion = "MR06-FieldProvenanceAndFallbackRegistry-v1";

    private static readonly HashSet<string> SkippedDirsAnyDepth = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "__pycache__", ".git", ".vs", "node_modules", "Tests", "tests"
    };

    private static readonly HashSet<string> SkippedTopLevelDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "logs", "backups", "tools", "docs", "scripts"
    };

    private static readonly HashSet<string> SkippedFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "CliSelfTestCommand.cs", "Batch2TestFixtures.cs", "Batch3PromptFixtures.cs",
        "V065TestFixtures.cs", "Audit18Agreements.cs", "LegacyStateDiffAdapter.cs"
    };

    private static readonly string[] FindMethodPrefixes =
    {
        "Find", "IndexOf", "LastIndexOf", "GetIndex", "Compare", "Locate", "Match"
    };

    private static readonly HashSet<string> SafePredicateMethods = new(StringComparer.Ordinal)
    {
        "Contains", "Equals", "StartsWith", "EndsWith", "Any"
    };

    private static readonly HashSet<string> TelemetryIdentifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        "Tokens", "Chars", "ActiveToolCount", "TotalLlmCalls", "LastLlmLatencyMs",
        "PromptTokens", "CompletionTokens", "TotalTokens", "InputTokens", "OutputTokens"
    };

    private static readonly HashSet<string> GameplayCollectionProps = new(StringComparer.Ordinal)
    {
        "Units", "Armies", "Squadrons", "ActiveBattles", "AttachedTerritoryIndices",
        "PendingTreatyPropositions", "ValidPlacementTiles", "StabilityBreakdown",
        "Actions", "AllThresholds", "AllThresholdsExact", "VisibleArenaTiles",
        "VisibleReinforcementEdges", "BattleActions", "ValidTiles", "ValidAccesses",
        "FrozenAccesses", "OwnArmies", "OwnSquadrons", "Settlements", "ExploitationTiles",
        "VisibleForeignArmies", "VisibleForeignSquadrons"
    };

    private static readonly HashSet<string> DisplayPlaceholders = new(StringComparer.Ordinal)
    {
        "unknown", "Unknown", "None", "N/A", "-", "?"
    };

    private static readonly HashSet<string> DomainDefaultStrings = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "Active", "Ready", "Peace", "War", "Hostile", "Allied", "Neutral",
        "Available", "Locked", "Patrolling", "Moving", "Attacking", "Sieging", "Defending", "Destroyed"
    };

    private static readonly HashSet<string> SentinelConstNames = new(StringComparer.Ordinal)
    {
        "MaxValue", "MinValue", "NaN"
    };

    private static readonly HashSet<string> NonNullableNumericTypes = new(StringComparer.Ordinal)
    {
        "int", "long", "short", "sbyte", "float", "double", "decimal",
        "Int32", "Int64", "Int16", "SByte", "Single", "Double", "Decimal",
        "System.Int32", "System.Int64", "System.Int16", "System.SByte",
        "System.Single", "System.Double", "System.Decimal"
    };

    private sealed class CliOptions
    {
        public string ProjectRoot = "";
        public string? AllowlistPath;
        public string? OutJsonPath;
        public string? OutCsvPath;
        public string Mode = "strict";
        public bool IncludeDtoSentinels;
        public bool IncludePython;
        public bool SelfTest;
    }

    internal sealed class RegistryEntry
    {
        public string Id { get; set; } = "";
        public string Domain { get; init; } = "";
        public string Layer { get; init; } = "";
        public string File { get; init; } = "";
        public int Line { get; init; }
        public int Column { get; init; }
        public string Symbol { get; init; } = "";
        public string? DtoType { get; init; }
        public string? DtoField { get; init; }
        public string? NativeSource { get; init; }
        public string PatternKind { get; init; } = "";
        public string RuleId { get; init; } = "";
        public string Classification { get; set; } = "";
        public string? AllowlistTicket { get; set; }
        public string? AllowlistReason { get; set; }
        public string CurrentExpression { get; init; } = "";
        public string NullSemantics { get; init; } = "";
        public string FowSafetyImpact { get; init; } = "";
        public string ReplacementTypeOrFix { get; init; } = "";
        public string TestImpact { get; init; } = "";
        public string Status { get; set; } = "";
        public string VerifiedBy { get; set; } = "";
    }

    internal static int RunCli(string[] args)
    {
        if (!TryParseArgs(args, out CliOptions opts, out string? usageError))
        {
            Console.Error.WriteLine(usageError);
            Console.Error.WriteLine("Usage: PlayerDataAudit <projectRoot> --fallback-audit [--allowlist <path>] [--out-json <path>] [--out-csv <path>] [--mode strict|report] [--include-dto-sentinels] [--include-python] [--self-test]");
            return ExitUsage;
        }

        if (!TestRules(out string? selfTestError))
        {
            Console.Error.WriteLine("FallbackAudit self-test failed: " + selfTestError);
            return ExitFallbackViolation;
        }

        if (opts.SelfTest && opts.AllowlistPath == null && opts.OutJsonPath == null && opts.OutCsvPath == null && !opts.IncludePython)
        {
            Console.WriteLine("FallbackAudit self-test PASSED (14 positive MP-* + 12 negative ALW-* controls).");
            return ExitOk;
        }

        if (!Directory.Exists(opts.ProjectRoot))
        {
            Console.Error.WriteLine($"Project root not found: '{opts.ProjectRoot}'.");
            return ExitUsage;
        }

        var allowlist = new List<AllowlistEntry>();
        if (opts.AllowlistPath != null)
        {
            if (!TryLoadAllowlist(opts.AllowlistPath, DateTime.UtcNow, out allowlist, out string? allowlistError))
            {
                Console.Error.WriteLine("Allowlist error: " + allowlistError);
                return ExitAllowlistError;
            }
        }

        List<string> csFiles = EnumerateProductionCsFiles(opts.ProjectRoot);
        var trees = new List<(string RelPath, string Layer, SyntaxTree Tree)>(csFiles.Count);
        var identifierReadCounts = new Dictionary<string, int>(StringComparer.Ordinal);

        for (int i = 0; i < csFiles.Count; i++)
        {
            string fullPath = csFiles[i];
            string relPath = NormalizeRelativePath(Path.GetRelativePath(opts.ProjectRoot, fullPath));
            string layer = ClassifyLayer(relPath);
            string text = File.ReadAllText(fullPath);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(text, path: relPath);
            trees.Add((relPath, layer, tree));
            CountIdentifierReads(tree.GetRoot(), identifierReadCounts);
        }

        var entries = new List<RegistryEntry>();
        int dtoPropSentinelCount = 0;
        int silentCatchCount = 0;

        for (int i = 0; i < trees.Count; i++)
        {
            var item = trees[i];
            var walker = new AuditWalker(item.RelPath, item.Layer, opts.IncludeDtoSentinels, identifierReadCounts);
            walker.Visit(item.Tree.GetRoot());
            entries.AddRange(walker.Entries);
            dtoPropSentinelCount += walker.DtoSentinelCount;
            silentCatchCount += walker.SilentCatchCount;
        }

        if (opts.IncludePython)
        {
            if (!TryScanPythonFiles(opts.ProjectRoot, out List<RegistryEntry> pyEntries, out string? pyError))
            {
                Console.Error.WriteLine("Python fallback scan failed: " + pyError);
                return ExitPythonScanError;
            }
            entries.AddRange(pyEntries);
        }

        entries.Sort(CompareEntries);
        for (int i = 0; i < entries.Count; i++)
            entries[i].Id = $"FB-{(i + 1):D4}";

        EvaluateAllowlist(
            allowlist,
            entries,
            out int mustPurgeCount,
            out int safeAllowlistCount,
            out int unallowlistedViolations,
            out List<string> maxCountMessages);

        List<AllowlistEntry> staleEntries = opts.AllowlistPath != null
            ? GetStaleAllowlistEntries(allowlist)
            : new List<AllowlistEntry>();

        string version = ReadArenaReleaseVersion(opts.ProjectRoot);
        if (opts.OutJsonPath != null)
            WriteJsonReport(opts.OutJsonPath, version, opts.Mode, entries, mustPurgeCount, safeAllowlistCount, dtoPropSentinelCount, silentCatchCount, unallowlistedViolations, staleEntries.Count);
        if (opts.OutCsvPath != null)
            WriteCsvReport(opts.OutCsvPath, entries);

        Console.WriteLine($"FallbackAudit mode={opts.Mode} files={trees.Count} total={entries.Count} mustPurge={mustPurgeCount} safe={safeAllowlistCount} dtoNeg1={dtoPropSentinelCount} silentCatch={silentCatchCount} unallowlisted={unallowlistedViolations} staleAllowlist={staleEntries.Count} maxCountExceeded={maxCountMessages.Count}");

        if (opts.Mode == "strict")
        {
            for (int i = 0; i < maxCountMessages.Count; i++)
                Console.Error.WriteLine("  " + maxCountMessages[i]);
        }

        if (unallowlistedViolations > 0 && opts.Mode == "strict")
        {
            int printed = 0;
            for (int i = 0; i < entries.Count && printed < 25; i++)
            {
                RegistryEntry e = entries[i];
                if (e.Classification == "MUST_PURGE")
                {
                    Console.Error.WriteLine($"  VIOLATION [{e.RuleId}] {e.File}:{e.Line} ({e.Symbol}): {e.CurrentExpression}");
                    printed++;
                }
            }
            if (unallowlistedViolations > printed)
                Console.Error.WriteLine($"  ... and {unallowlistedViolations - printed} more unallowlisted violation(s).");
        }

        if (opts.Mode == "strict" && (unallowlistedViolations > 0 || maxCountMessages.Count > 0))
            return ExitFallbackViolation;

        if (staleEntries.Count > 0)
        {
            for (int i = 0; i < staleEntries.Count; i++)
            {
                AllowlistEntry s = staleEntries[i];
                Console.Error.WriteLine($"  STALE ALLOWLIST [{s.RuleId}] {s.File} ({s.Symbol}) ticket={s.Ticket}");
            }
            return ExitAllowlistError;
        }

        return ExitOk;
    }

    internal static bool TestRules(out string? error)
    {
        var positiveCases = new (string RuleId, string Code, bool IncludeDto)[]
        {
            ("MP-NUM-ZERO", "class C { int M(X x) { return x.Value ?? 0; } }", false),
            ("MP-COLL-COUNT-ZERO", "class C { int M(X a) { return a.Units?.Count ?? 0; } }", false),
            ("MP-GUID-ZERO", "class C { ulong M(X q) { return q.UnitGuid ?? 0UL; } }", false),
            ("MP-NUM-LITERAL", "class C { int M(int? w) { return w ?? 76; } }", false),
            ("MP-NEG1-COALESCE", "class C { int M(int? x) { return x ?? -1; } }", false),
            ("MP-PARAM-ZERO", "class C { int M(int? afterTurn) { return afterTurn ?? 0; } }", false),
            ("MP-BOOL-FAILOPEN", "class C { bool M(bool? f) { return f ?? true; } }", false),
            ("MP-BOOL-DEFAULT", "class C { bool M(X p) { return p?.IsAllowed ?? false; } }", false),
            ("MP-SENTINEL-LITERAL", "class C { int M(int? r) { return r ?? int.MaxValue; } }", false),
            ("MP-GVOD-NULLABLE", "class C { bool M(bool? u) { return !u.GetValueOrDefault(); } }", false),
            ("MP-RET-NEG1", "class C { int GetTurn() { return -1; } }", false),
            ("MP-STR-DOMAIN-DEFAULT", "class C { string M(string s) { return s ?? \"Idle\"; } }", false),
            ("MP-EMPTY-CATCH", "class C { int _errs; void M() { try { F(); } catch { _errs++; } } void F() {} }", false),
            ("MP-DTO-NEG1", "class SampleDto { public int TileIndex { get; set; } = -1; }", true)
        };

        var negativeCases = new (string RuleId, string Code, string RelPath, bool IncludeDto)[]
        {
            ("ALW-EMPTY-STR-OR-NULL", "class C { string M(string a) { return a ?? string.Empty; } }", "src/HumankindLLMBridge/Sample.cs", false),
            ("ALW-EMPTY-COLL", "class C { object M(object a) { return a ?? new List<int>(); } }", "src/HumankindLLMBridge/Sample.cs", false),
            ("ALW-FAIL-FAST", "class C { object M(object a) { return a ?? throw new Exception(); } }", "src/HumankindLLMBridge/Sample.cs", false),
            ("ALW-DISPLAY-PLACEHOLDER", "class C { string M(string a) { return a ?? \"unknown\"; } }", "src/HumankindArena.CliHost/Sample.cs", false),
            ("ALW-BOUNDS-LEN", "class C { bool M(int n, int[] arr) { return n > (arr?.Length ?? 0); } }", "src/HumankindLLMBridge/Sample.cs", false),
            ("ALW-TELEMETRY-COUNT", "class C { int M(X t) { return t.TotalLlmCalls ?? 0; } }", "src/HumankindArena.Orchestrator/Sample.cs", false),
            ("ALW-UI-CLAMP", "class C { int M(int? limit) { return Math.Clamp(limit ?? 25, 1, 500); } }", "src/HumankindArena.WebDashboard/Sample.cs", false),
            ("ALW-STR-PREDICATE", "class C { bool M(string s) { return s?.Contains(\"x\") ?? false; } }", "src/HumankindArena.CliHost/Sample.cs", false),
            ("ALW-SOURCE-CHAIN", "class C { int M(int? a, int b) { return a ?? b; } }", "src/HumankindLLMBridge/Sample.cs", false),
            ("ALW-DICT-STR-GET", "class C { string M(D d) { return d.GetValueOrDefault(\"k\"); } }", "src/HumankindArena.Orchestrator/Sample.cs", false),
            ("ALW-FINDINDEX-SENTINEL", "class C { int FindTile(L l) { return l?.FindIndex(x => true) ?? -1; } }", "src/HumankindLLMBridge/Sample.cs", false),
            ("ALW-NATIVE-SENTINEL", "class SampleDto { [NativeSentinel(\"Invalid tile\")] public int TileIndex { get; set; } = -1; }", "src/HumankindArena.Contracts/SampleDto.cs", true)
        };

        for (int i = 0; i < positiveCases.Length; i++)
        {
            var tc = positiveCases[i];
            string relPath = tc.IncludeDto ? "src/HumankindArena.Contracts/SampleDto.cs" : "src/HumankindLLMBridge/Sample.cs";
            string layer = ClassifyLayer(relPath);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(tc.Code, path: relPath);
            var reads = new Dictionary<string, int>(StringComparer.Ordinal);
            CountIdentifierReads(tree.GetRoot(), reads);
            var walker = new AuditWalker(relPath, layer, tc.IncludeDto, reads);
            walker.Visit(tree.GetRoot());
            bool hit = walker.Entries.Any(e => e.Classification == "MUST_PURGE" && e.RuleId == tc.RuleId);
            if (!hit)
            {
                string got = string.Join(",", walker.Entries.Select(e => $"{e.RuleId}:{e.Classification}"));
                error = $"Positive control '{tc.RuleId}' failed (got [{got}]).";
                return false;
            }
        }

        for (int i = 0; i < negativeCases.Length; i++)
        {
            var tc = negativeCases[i];
            string layer = ClassifyLayer(tc.RelPath);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(tc.Code, path: tc.RelPath);
            var reads = new Dictionary<string, int>(StringComparer.Ordinal);
            CountIdentifierReads(tree.GetRoot(), reads);
            var walker = new AuditWalker(tc.RelPath, layer, tc.IncludeDto, reads);
            walker.Visit(tree.GetRoot());
            bool bad = walker.Entries.Any(e => e.Classification == "MUST_PURGE");
            bool expectedSafe = walker.Entries.Any(e => e.Classification == "SAFE_ALLOWLIST" && e.RuleId == tc.RuleId);
            if (bad || !expectedSafe)
            {
                string got = string.Join(",", walker.Entries.Select(e => $"{e.RuleId}:{e.Classification}"));
                error = $"Negative control '{tc.RuleId}' failed (got [{got}]).";
                return false;
            }
        }

        if (!TestDomainAndAllowlistPinning(out error))
            return false;

        error = null;
        return true;
    }

    private static bool TryParseArgs(string[] args, out CliOptions opts, out string? error)
    {
        opts = new CliOptions();
        error = null;
        if (args.Length < 2)
        {
            error = "Missing <projectRoot> or --fallback-audit.";
            return false;
        }
        opts.ProjectRoot = Path.GetFullPath(args[0]);
        for (int i = 2; i < args.Length; i++)
        {
            string flag = args[i];
            switch (flag)
            {
                case "--allowlist":
                    if (++i >= args.Length) { error = "Missing value for --allowlist."; return false; }
                    opts.AllowlistPath = Path.GetFullPath(args[i]);
                    break;
                case "--out-json":
                    if (++i >= args.Length) { error = "Missing value for --out-json."; return false; }
                    opts.OutJsonPath = Path.GetFullPath(args[i]);
                    break;
                case "--out-csv":
                    if (++i >= args.Length) { error = "Missing value for --out-csv."; return false; }
                    opts.OutCsvPath = Path.GetFullPath(args[i]);
                    break;
                case "--mode":
                    if (++i >= args.Length) { error = "Missing value for --mode."; return false; }
                    string mode = args[i].Trim().ToLowerInvariant();
                    if (mode != "strict" && mode != "report") { error = $"Invalid --mode '{args[i]}'; expected 'strict' or 'report'."; return false; }
                    opts.Mode = mode;
                    break;
                case "--include-dto-sentinels":
                    opts.IncludeDtoSentinels = true;
                    break;
                case "--include-python":
                    opts.IncludePython = true;
                    break;
                case "--self-test":
                    opts.SelfTest = true;
                    break;
                default:
                    error = $"Unknown option '{flag}' for --fallback-audit.";
                    return false;
            }
        }
        return true;
    }

    private static List<string> EnumerateProductionCsFiles(string root)
    {
        var results = new List<string>();
        string srcDir = Path.Combine(root, "src");
        if (!Directory.Exists(srcDir)) return results;

        var stack = new Stack<string>();
        stack.Push(srcDir);
        while (stack.Count > 0)
        {
            string dir = stack.Pop();
            foreach (string sub in Directory.EnumerateDirectories(dir))
            {
                string name = Path.GetFileName(sub);
                if (SkippedDirsAnyDepth.Contains(name)) continue;
                if (string.Equals(dir, root, StringComparison.OrdinalIgnoreCase) && SkippedTopLevelDirs.Contains(name)) continue;
                stack.Push(sub);
            }
            foreach (string file in Directory.EnumerateFiles(dir, "*.cs"))
            {
                if (SkippedFiles.Contains(Path.GetFileName(file))) continue;
                results.Add(file);
            }
        }

        results.Sort(StringComparer.OrdinalIgnoreCase);
        return results;
    }

    private static string ClassifyLayer(string relPath)
    {
        if (relPath.StartsWith("src/HumankindArena.Contracts/", StringComparison.OrdinalIgnoreCase)) return "Contracts";
        if (relPath.StartsWith("src/HumankindLLMBridge/", StringComparison.OrdinalIgnoreCase)) return "Bridge";
        if (relPath.StartsWith("src/HumankindArena.Orchestrator/", StringComparison.OrdinalIgnoreCase)) return "Orchestrator";
        if (relPath.StartsWith("src/HumankindArena.CliHost/", StringComparison.OrdinalIgnoreCase)) return "CliHost";
        if (relPath.StartsWith("src/HumankindArena.WebDashboard/", StringComparison.OrdinalIgnoreCase)) return "WebDashboard";
        if (relPath.StartsWith("src/HumankindArena.OverlayHud/", StringComparison.OrdinalIgnoreCase)) return "OverlayHud";
        if (relPath.StartsWith("src/PlayerScope/", StringComparison.OrdinalIgnoreCase)) return "PlayerScope";
        if (relPath.StartsWith("tools/Observer/", StringComparison.OrdinalIgnoreCase)) return "Observer";
        if (relPath.StartsWith("tools/ScenarioBank/", StringComparison.OrdinalIgnoreCase)) return "ScenarioBank";
        return "Platform";
    }

    internal static string ClassifyDomain(string relPath)
    {
        string lower = relPath.ToLowerInvariant();
        if (lower.Contains("battle") || lower.Contains("military") || lower.Contains("siege") ||
            lower.Contains("tactical") || lower.Contains("strike") || lower.Contains("armycursor") ||
            lower.Contains("army") || lower.Contains("airdisband") || lower.Contains("airproduction") ||
            lower.Contains("combatandair") || lower.Contains("formation") || lower.Contains("mercenary") ||
            lower.Contains("squadron") || lower.Contains("stealth") || lower.Contains("surveillance") ||
            lower.Contains("combat") || lower.Contains("surrender") || lower.Contains("bombard") ||
            lower.Contains("ransack") || lower.Contains("infiltrat") || lower.Contains("nuclear") ||
            lower.Contains("reinforc") || lower.Contains("deployment") || lower.Contains("militia") ||
            lower.Contains("patrol") || lower.Contains("v065followuprenderfacts") ||
            lower.Contains("v065renderfacts") || lower.Contains("latewartelemetry") ||
            lower.Contains("latewar") || lower.Contains("statediffverifier") ||
            lower.Contains("militarydiffverifier") || lower.Contains("settlementspawnfacts") ||
            lower.Contains("agentstandaloneevidence") || lower.Contains("warandvassal") ||
            lower.Contains("fieldoperations") || lower.Contains("tradetheft"))
            return "MR-06";
        if (lower.Contains("economy") || lower.Contains("diplom") || lower.Contains("society") ||
            lower.Contains("religion") || lower.Contains("settlement") || lower.Contains("city") ||
            lower.Contains("webdashboard") || lower.Contains("overlayhud") || lower.Contains("observer") ||
            lower.Contains("scenariobank") || lower.Contains("research") || lower.Contains("trade") ||
            lower.Contains("grievance") || lower.Contains("congress") || lower.Contains("treasury") ||
            lower.Contains("consulate") || lower.Contains("wonder") || lower.Contains("civic") ||
            lower.Contains("culture") || lower.Contains("erastar"))
            return "MR-07";
        return "Platform";
    }

    private static void CountIdentifierReads(SyntaxNode root, Dictionary<string, int> reads)
    {
        foreach (IdentifierNameSyntax id in root.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            SyntaxNode? parent = id.Parent;
            if (parent is PrefixUnaryExpressionSyntax pu &&
                (pu.IsKind(SyntaxKind.PreIncrementExpression) || pu.IsKind(SyntaxKind.PreDecrementExpression)))
                continue;
            if (parent is PostfixUnaryExpressionSyntax post &&
                (post.IsKind(SyntaxKind.PostIncrementExpression) || post.IsKind(SyntaxKind.PostDecrementExpression)))
                continue;
            if (parent is AssignmentExpressionSyntax assign && ReferenceEquals(assign.Left, id))
                continue;
            if (parent is MemberAccessExpressionSyntax ma && ReferenceEquals(ma.Name, id))
            {
                SyntaxNode? maParent = ma.Parent;
                if (maParent is PrefixUnaryExpressionSyntax mpu &&
                    (mpu.IsKind(SyntaxKind.PreIncrementExpression) || mpu.IsKind(SyntaxKind.PreDecrementExpression)))
                    continue;
                if (maParent is PostfixUnaryExpressionSyntax mpost &&
                    (mpost.IsKind(SyntaxKind.PostIncrementExpression) || mpost.IsKind(SyntaxKind.PostDecrementExpression)))
                    continue;
                if (maParent is AssignmentExpressionSyntax massign && ReferenceEquals(massign.Left, ma))
                    continue;
            }
            string name = id.Identifier.ValueText;
            reads[name] = reads.TryGetValue(name, out int count) ? count + 1 : 1;
        }
    }

    private sealed class AuditWalker : CSharpSyntaxWalker
    {
        private readonly string _relPath;
        private readonly string _layer;
        private readonly string _domain;
        private readonly bool _includeDtoSentinels;
        private readonly Dictionary<string, int> _reads;

        public readonly List<RegistryEntry> Entries = new();
        public int DtoSentinelCount;
        public int SilentCatchCount;

        public AuditWalker(string relPath, string layer, bool includeDtoSentinels, Dictionary<string, int> reads)
        {
            _relPath = relPath;
            _layer = layer;
            _domain = ClassifyDomain(relPath);
            _includeDtoSentinels = includeDtoSentinels;
            _reads = reads;
        }

        public override void VisitBinaryExpression(BinaryExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.CoalesceExpression))
                ClassifyCoalesce(node, node.Left, node.Right, "Coalesce");
            base.VisitBinaryExpression(node);
        }

        public override void VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.CoalesceAssignmentExpression))
                ClassifyCoalesce(node, node.Left, node.Right, "CoalesceAssign");
            else if (_relPath.EndsWith("BattleAckShimPlanner.cs", StringComparison.OrdinalIgnoreCase) &&
                     node.Left is IdentifierNameSyntax id && id.Identifier.ValueText == "EmpireIndex" &&
                     IsNegOneLiteral(node.Right))
            {
                Add(node, "CoalesceAssign", "ALW-NATIVE-SENTINEL", "SAFE_ALLOWLIST", "NativeInvalidSentinel",
                    "None", "Keep IL-verified broadcast sentinel for orders 132/153.", "ALLOWLISTED_PERMANENT", "MR-06");
            }
            base.VisitAssignmentExpression(node);
        }

        public override void VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            string? methodName = GetInvokedMethodName(node);
            if (methodName == "GetValueOrDefault")
            {
                int argCount = node.ArgumentList.Arguments.Count;
                if (argCount == 0)
                {
                    Add(node, "GetValueOrDefault", "MP-GVOD-NULLABLE", "MUST_PURGE", "UnknownMissingSource",
                        "FailOpenRisk", "Replace .GetValueOrDefault() with explicit nullable check (is T v / HasValue).", "OPEN", "Pending");
                }
                else if (argCount == 1)
                {
                    string receiver = GetReceiverLeafName(node.Expression);
                    bool isHistogram = IsInsideHistogramIncrement(node);
                    bool isRiskyDict = receiver.EndsWith("Counts", StringComparison.Ordinal) ||
                                       receiver.EndsWith("Stocks", StringComparison.Ordinal) ||
                                       receiver.EndsWith("Waves", StringComparison.Ordinal) ||
                                       receiver.EndsWith("Map", StringComparison.Ordinal);
                    if (isRiskyDict && !isHistogram)
                    {
                        Add(node, "GetValueOrDefault", "MP-GVOD-NULLABLE", "MUST_PURGE", "UnknownMissingSource",
                            "FailOpenRisk", "Verify missing dictionary key explicitly via TryGetValue.", "OPEN", "Pending");
                    }
                    else
                    {
                        string ruleId = isHistogram ? "ALW-DICT-HISTOGRAM" : "ALW-DICT-STR-GET";
                        Add(node, "GetValueOrDefault", ruleId, "SAFE_ALLOWLIST", "UnknownMissingSource",
                            "None", "Dictionary lookup returning null/default histogram count.", "ALLOWLISTED_PERMANENT", "MR-06");
                    }
                }
            }
            base.VisitInvocationExpression(node);
        }

        public override void VisitReturnStatement(ReturnStatementSyntax node)
        {
            if (node.Expression != null && IsNegOneLiteral(node.Expression))
                ClassifyReturnNeg1(node);
            base.VisitReturnStatement(node);
        }

        public override void VisitArrowExpressionClause(ArrowExpressionClauseSyntax node)
        {
            if (node.Parent is BaseMethodDeclarationSyntax && IsNegOneLiteral(node.Expression))
                ClassifyReturnNeg1(node);
            base.VisitArrowExpressionClause(node);
        }

        public override void VisitCatchClause(CatchClauseSyntax node)
        {
            bool isSilent = IsSilentCatch(node, out bool isCounterOnly);
            if (isSilent)
            {
                SilentCatchCount++;
                string fix = isCounterOnly
                    ? "Expose incremented error counter in status/telemetry or log rate-limited warning."
                    : "Record exception via CaptureDiagnostics/warning counter or narrow exception filter.";
                Add(node, "SilentCatch", "MP-EMPTY-CATCH", "MUST_PURGE", "UnknownMissingSource",
                    "FailOpenRisk", fix, "OPEN", "Pending");
            }
            base.VisitCatchClause(node);
        }

        public override void VisitPropertyDeclaration(PropertyDeclarationSyntax node)
        {
            if (_layer == "Contracts" && node.Initializer != null && IsNegOneLiteral(node.Initializer.Value))
            {
                string typeText = node.Type.ToString().Trim();
                if (!typeText.EndsWith("?", StringComparison.Ordinal) && NonNullableNumericTypes.Contains(typeText))
                {
                    DtoSentinelCount++;
                    bool hasAttr = HasNativeSentinelAttribute(node.AttributeLists);
                    if (hasAttr)
                    {
                        Add(node, "DtoPropNeg1", "ALW-NATIVE-SENTINEL", "SAFE_ALLOWLIST", "NativeInvalidSentinel",
                            "None", "Annotated [NativeSentinel] DTO wire sentinel.", "ALLOWLISTED_PERMANENT", "MR-06",
                            GetEnclosingTypeName(node), node.Identifier.ValueText);
                    }
                    else if (_includeDtoSentinels)
                    {
                        Add(node, "DtoPropNeg1", "MP-DTO-NEG1", "MUST_PURGE", "NativeInvalidSentinel",
                            "FailOpenRisk", "Migrate to nullable T? or annotate [NativeSentinel(\"...\")].", "OPEN", "Pending",
                            GetEnclosingTypeName(node), node.Identifier.ValueText);
                    }
                }
            }
            base.VisitPropertyDeclaration(node);
        }

        private void ClassifyCoalesce(SyntaxNode node, ExpressionSyntax rawLeft, ExpressionSyntax rawRight, string kind)
        {
            ExpressionSyntax left = UnwrapParens(rawLeft);
            ExpressionSyntax right = UnwrapParens(rawRight);

            if (right is ThrowExpressionSyntax)
            {
                Add(node, kind, "ALW-FAIL-FAST", "SAFE_ALLOWLIST", "UnknownMissingSource", "None", "Explicit fail-fast throw.", "ALLOWLISTED_PERMANENT", "MR-06");
                return;
            }
            if (right.IsKind(SyntaxKind.NullLiteralExpression) || IsEmptyStringExpr(right))
            {
                Add(node, kind, "ALW-EMPTY-STR-OR-NULL", "SAFE_ALLOWLIST", "UnknownMissingSource", "None", "Harmless empty-string/null normalization.", "ALLOWLISTED_PERMANENT", "MR-06");
                return;
            }
            if (IsEmptyCollectionExpr(right))
            {
                Add(node, kind, "ALW-EMPTY-COLL", "SAFE_ALLOWLIST", "EmptyCollection", "None", "Empty container initialization.", "ALLOWLISTED_PERMANENT", "MR-06");
                return;
            }
            if (right is LiteralExpressionSyntax strLit && strLit.IsKind(SyntaxKind.StringLiteralExpression))
            {
                string val = strLit.Token.ValueText;
                if (DomainDefaultStrings.Contains(val))
                {
                    Add(node, kind, "MP-STR-DOMAIN-DEFAULT", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                        $"Preserve null/unknown instead of fabricating '{val}' domain state.", "OPEN", "Pending");
                    return;
                }
                string ruleId = DisplayPlaceholders.Contains(val) ? "ALW-DISPLAY-PLACEHOLDER" : "ALW-LABEL-STR";
                Add(node, kind, ruleId, "SAFE_ALLOWLIST", "DisplayOnly", "None", "Display label/placeholder string.", "ALLOWLISTED_PERMANENT", "MR-06");
                return;
            }
            if (right.IsKind(SyntaxKind.TrueLiteralExpression))
            {
                Add(node, kind, "MP-BOOL-FAILOPEN", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                    "Replace ?? true with fail-closed == true or explicit bool? unknown branch.", "OPEN", "Pending");
                return;
            }
            if (right.IsKind(SyntaxKind.FalseLiteralExpression))
            {
                if (IsSafePredicateCall(left))
                    Add(node, kind, "ALW-STR-PREDICATE", "SAFE_ALLOWLIST", "UnknownMissingSource", "None", "Null-safe string/tag predicate.", "ALLOWLISTED_PERMANENT", "MR-06");
                else if (_layer == "OverlayHud")
                    Add(node, kind, "ALW-HUD-DEFAULT", "SAFE_ALLOWLIST", "DisplayOnly", "None", "Read-only OverlayHud status default.", "ALLOWLISTED_PERMANENT", "MR-06");
                else
                    Add(node, kind, "MP-BOOL-DEFAULT", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                        "Preserve bool? tri-state or check == true explicitly with unknown handling.", "OPEN", "Pending");
                return;
            }
            if (IsSentinelLiteral(right))
            {
                Add(node, kind, "MP-SENTINEL-LITERAL", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                    "Use nullable sorting/comparison instead of MaxValue/MinValue/NaN sentinel.", "OPEN", "Pending");
                return;
            }
            if (IsNegOneLiteral(right))
            {
                string leftText = left.ToString();
                if (leftText.Contains("FindIndex(", StringComparison.Ordinal) ||
                    leftText.Contains("IndexOf(", StringComparison.Ordinal) ||
                    leftText.Contains("LastIndexOf(", StringComparison.Ordinal))
                {
                    Add(node, kind, "ALW-FINDINDEX-SENTINEL", "SAFE_ALLOWLIST", "NativeInvalidSentinel", "None", "Standard .NET IndexOf/FindIndex -1 sentinel.", "ALLOWLISTED_PERMANENT", "MR-06");
                    return;
                }
                if (_relPath.EndsWith("PlayerEventIdentity.cs", StringComparison.OrdinalIgnoreCase) &&
                    leftText.EndsWith(".Length", StringComparison.Ordinal))
                {
                    Add(node, kind, "ALW-HASH-LENGTH-SENTINEL", "SAFE_ALLOWLIST", "NativeInvalidSentinel", "None", "Canonical hash framing distinguishes null from empty string.", "ALLOWLISTED_PERMANENT", "MR-06");
                    return;
                }
                if (_relPath.EndsWith("BattleQueryViewer.cs", StringComparison.OrdinalIgnoreCase) &&
                    leftText.Contains("PenultimateTileIndex", StringComparison.Ordinal))
                {
                    Add(node, kind, "ALW-NATIVE-SENTINEL-CMP", "SAFE_ALLOWLIST", "NativeInvalidSentinel", "None", "Compares against native RequestBattleUnitActionAt -1 wire sentinel.", "ALLOWLISTED_PERMANENT", "MR-06");
                    return;
                }
                BaseMethodDeclarationSyntax? enclosingMethod = node.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
                if (enclosingMethod != null && (HasNativeSentinelAttribute(enclosingMethod.AttributeLists) || HasNativeSentinelDoc(enclosingMethod)))
                {
                    Add(node, kind, "ALW-NATIVE-SENTINEL", "SAFE_ALLOWLIST", "NativeInvalidSentinel", "None", "Explicitly annotated [NativeSentinel] / @native-sentinel method.", "ALLOWLISTED_PERMANENT", "MR-06");
                    return;
                }
                Add(node, kind, "MP-NEG1-COALESCE", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                    "Propagate nullable int?/float?/decimal? instead of coalescing to -1.", "OPEN", "Pending");
                return;
            }
            if (IsZeroLiteral(right))
            {
                string leaf = GetLeafIdentifier(left);
                if (TelemetryIdentifiers.Contains(leaf))
                {
                    Add(node, kind, "ALW-TELEMETRY-COUNT", "SAFE_ALLOWLIST", "DisplayOnly", "None", "Non-gameplay telemetry counter.", "ALLOWLISTED_PERMANENT", "MR-06");
                    return;
                }
                if (IsBoundsLengthCheck(node, left))
                {
                    Add(node, kind, "ALW-BOUNDS-LEN", "SAFE_ALLOWLIST", "BoundsCheck", "None", "Bounds comparison on array/string length.", "ALLOWLISTED_PERMANENT", "MR-06");
                    return;
                }
                if (IsGuidZeroCoalesce(node, left, right))
                {
                    Add(node, kind, "MP-GUID-ZERO", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                        "Propagate ulong? or skip nulls; never coalesce missing entity GUID to 0UL.", "OPEN", "Pending");
                    return;
                }
                if (IsMethodParameter(node, left))
                {
                    Add(node, kind, "MP-PARAM-ZERO", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                        "Validate required parameter instead of defaulting to 0.", "OPEN", "Pending");
                    return;
                }
                if (IsCollectionCountCoalesce(left))
                {
                    Add(node, kind, "MP-COLL-COUNT-ZERO", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                        "Guard null list as unknown separately from empty list count 0.", "OPEN", "Pending");
                    return;
                }
                Add(node, kind, "MP-NUM-ZERO", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                    "Propagate nullable numeric type or fail closed when source reading is missing.", "OPEN", "Pending");
                return;
            }
            if (IsNumericLiteral(right))
            {
                if (IsInsideMathClampFirstArg(node))
                {
                    Add(node, kind, "ALW-UI-CLAMP", "SAFE_ALLOWLIST", "DisplayOnly", "None", "UI pagination/display Math.Clamp default.", "ALLOWLISTED_PERMANENT", "MR-06");
                    return;
                }
                Add(node, kind, "MP-NUM-LITERAL", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                    "Remove hardcoded numeric fallback literal; preserve nullable unknown state.", "OPEN", "Pending");
                return;
            }

            Add(node, kind, "ALW-SOURCE-CHAIN", "SAFE_ALLOWLIST", "UnknownMissingSource", "None",
                "Verified identifier/member source fallback chain.", "ALLOWLISTED_PERMANENT", "MR-06");
        }

        private void ClassifyReturnNeg1(SyntaxNode node)
        {
            BaseMethodDeclarationSyntax? method = node.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
            if (method == null) return;
            string name = method is MethodDeclarationSyntax md ? md.Identifier.ValueText : "";
            for (int i = 0; i < FindMethodPrefixes.Length; i++)
            {
                if (name.StartsWith(FindMethodPrefixes[i], StringComparison.Ordinal))
                {
                    Add(node, "ReturnNeg1", "ALW-FINDINDEX-SENTINEL", "SAFE_ALLOWLIST", "NativeInvalidSentinel", "None",
                        "Standard search/index method returning -1.", "ALLOWLISTED_PERMANENT", "MR-06");
                    return;
                }
            }
            if (HasNativeSentinelAttribute(method.AttributeLists) || HasNativeSentinelDoc(method))
            {
                Add(node, "ReturnNeg1", "ALW-NATIVE-SENTINEL", "SAFE_ALLOWLIST", "NativeInvalidSentinel", "None",
                    "Explicitly annotated @native-sentinel / [NativeSentinel] method.", "ALLOWLISTED_PERMANENT", "MR-06");
                return;
            }
            Add(node, "ReturnNeg1", "MP-RET-NEG1", "MUST_PURGE", "UnknownMissingSource", "FailOpenRisk",
                "Return nullable T? (null = unknown) instead of magic -1 sentinel.", "OPEN", "Pending");
        }

        private bool IsSilentCatch(CatchClauseSyntax node, out bool isCounterOnly)
        {
            isCounterOnly = false;
            SyntaxList<StatementSyntax> stmts = node.Block.Statements;
            if (stmts.Count == 0) return true;
            if (stmts.Count != 1) return false;
            StatementSyntax single = stmts[0];
            if (single is ContinueStatementSyntax || single is BreakStatementSyntax) return true;
            if (single is ReturnStatementSyntax ret)
            {
                if (ret.Expression == null) return true;
                ExpressionSyntax expr = UnwrapParens(ret.Expression);
                if (expr.IsKind(SyntaxKind.NullLiteralExpression) ||
                    expr.IsKind(SyntaxKind.FalseLiteralExpression) ||
                    expr.IsKind(SyntaxKind.TrueLiteralExpression))
                    return true;
            }
            if (single is ExpressionStatementSyntax es)
            {
                string? counterName = ExtractIncrementTargetName(es.Expression);
                if (counterName != null && (!_reads.TryGetValue(counterName, out int readCount) || readCount == 0))
                {
                    isCounterOnly = true;
                    return true;
                }
            }
            return false;
        }

        private void Add(
            SyntaxNode node,
            string patternKind,
            string ruleId,
            string classification,
            string nullSemantics,
            string fowSafetyImpact,
            string fix,
            string status,
            string verifiedBy,
            string? dtoType = null,
            string? dtoField = null)
        {
            FileLinePositionSpan span = node.SyntaxTree.GetLineSpan(node.Span);
            string snippet = CollapseWhitespace(node.ToString());
            if (snippet.Length > 180) snippet = snippet.Substring(0, 177) + "...";

            Entries.Add(new RegistryEntry
            {
                Domain = _domain,
                Layer = _layer,
                File = _relPath,
                Line = span.StartLinePosition.Line + 1,
                Column = span.StartLinePosition.Character + 1,
                Symbol = GetEnclosingSymbol(node),
                DtoType = dtoType,
                DtoField = dtoField,
                NativeSource = null,
                PatternKind = patternKind,
                RuleId = ruleId,
                Classification = classification,
                CurrentExpression = snippet,
                NullSemantics = nullSemantics,
                FowSafetyImpact = fowSafetyImpact,
                ReplacementTypeOrFix = fix,
                TestImpact = "PlayerDataAudit --fallback-audit",
                Status = status,
                VerifiedBy = verifiedBy
            });
        }
    }

}
