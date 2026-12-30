using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

internal static partial class FallbackAudit
{
    internal const string AllowlistSchemaVersion = "MR06-FallbackAuditAllowlist-v1";

    internal sealed class AllowlistEntry
    {
        public string RuleId { get; init; } = "";
        public string File { get; init; } = "";
        public string Symbol { get; init; } = "";
        public string Reason { get; init; } = "";
        public string Owner { get; init; } = "";
        public string Ticket { get; init; } = "";
        public string ExpiresOrPermanent { get; init; } = "";
        public int? MaxCount { get; init; }
        public string? ExpressionContains { get; init; }
        public int MatchedCount { get; set; }
        public int OverCount { get; set; }
    }

    internal static bool TryLoadAllowlist(
        string allowlistPath,
        DateTime utcToday,
        out List<AllowlistEntry> entries,
        out string? error)
    {
        entries = new List<AllowlistEntry>();
        error = null;

        if (!File.Exists(allowlistPath))
        {
            error = $"Allowlist file not found: '{allowlistPath}'.";
            return false;
        }

        JsonDocument doc;
        try
        {
            string raw = File.ReadAllText(allowlistPath);
            doc = JsonDocument.Parse(raw);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            error = $"Failed to parse allowlist JSON '{allowlistPath}': {ex.Message}";
            return false;
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "Allowlist root must be a JSON object.";
                return false;
            }

            if (!root.TryGetProperty("schemaVersion", out JsonElement schemaEl) ||
                schemaEl.ValueKind != JsonValueKind.String ||
                schemaEl.GetString() != AllowlistSchemaVersion)
            {
                error = $"Allowlist 'schemaVersion' must equal '{AllowlistSchemaVersion}'.";
                return false;
            }

            if (!root.TryGetProperty("entries", out JsonElement arrEl) ||
                arrEl.ValueKind != JsonValueKind.Array)
            {
                error = "Allowlist must contain an 'entries' JSON array.";
                return false;
            }

            int index = 0;
            foreach (JsonElement item in arrEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    error = $"Allowlist entries[{index}] must be a JSON object.";
                    return false;
                }

                if (!TryReadRequiredString(item, "ruleId", index, out string ruleId, out error) ||
                    !TryReadRequiredString(item, "file", index, out string file, out error) ||
                    !TryReadRequiredString(item, "symbol", index, out string symbol, out error) ||
                    !TryReadRequiredString(item, "reason", index, out string reason, out error) ||
                    !TryReadRequiredString(item, "owner", index, out string owner, out error) ||
                    !TryReadRequiredString(item, "ticket", index, out string ticket, out error) ||
                    !TryReadRequiredString(item, "expiresOrPermanent", index, out string expires, out error))
                {
                    return false;
                }

                string normalizedFile = NormalizeRelativePath(file);
                if (string.IsNullOrEmpty(normalizedFile) ||
                    normalizedFile.StartsWith("/", StringComparison.Ordinal) ||
                    normalizedFile.Contains("..", StringComparison.Ordinal) ||
                    normalizedFile.Contains(':', StringComparison.Ordinal))
                {
                    error = $"Allowlist entries[{index}].file must be a relative forward-slash path without traversal: '{file}'.";
                    return false;
                }

                if (!string.Equals(expires, "permanent", StringComparison.Ordinal))
                {
                    if (!DateTime.TryParseExact(
                            expires,
                            "yyyy-MM-dd",
                            CultureInfo.InvariantCulture,
                            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                            out DateTime expiryDate))
                    {
                        error = $"Allowlist entries[{index}].expiresOrPermanent must be 'permanent' or 'YYYY-MM-DD': '{expires}'.";
                        return false;
                    }

                    if (expiryDate.Date < utcToday.Date)
                    {
                        error = $"Allowlist entries[{index}] ({ruleId} {normalizedFile} {symbol}) expired on {expiryDate:yyyy-MM-dd}.";
                        return false;
                    }
                }

                int? maxCount = null;
                if (item.TryGetProperty("maxCount", out JsonElement maxEl) && maxEl.ValueKind != JsonValueKind.Null)
                {
                    if (maxEl.ValueKind != JsonValueKind.Number || !maxEl.TryGetInt32(out int mc) || mc < 1)
                    {
                        error = $"Allowlist entries[{index}].maxCount must be a positive integer >= 1.";
                        return false;
                    }
                    maxCount = mc;
                }

                string? expressionContains = null;
                if (item.TryGetProperty("expressionContains", out JsonElement exprEl) && exprEl.ValueKind != JsonValueKind.Null)
                {
                    if (exprEl.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(exprEl.GetString()))
                    {
                        error = $"Allowlist entries[{index}].expressionContains must be a non-empty string.";
                        return false;
                    }
                    expressionContains = exprEl.GetString()!.Trim();
                }

                entries.Add(new AllowlistEntry
                {
                    RuleId = ruleId,
                    File = normalizedFile,
                    Symbol = symbol,
                    Reason = reason,
                    Owner = owner,
                    Ticket = ticket,
                    ExpiresOrPermanent = expires,
                    MaxCount = maxCount,
                    ExpressionContains = expressionContains
                });
                index++;
            }
        }

        return true;
    }

    internal static AllowlistEntry? FindMatchingAllowlistEntry(
        List<AllowlistEntry> allowlist,
        RegistryEntry entry)
    {
        AllowlistEntry? cappedMatch = null;
        for (int i = 0; i < allowlist.Count; i++)
        {
            AllowlistEntry candidate = allowlist[i];
            if (!string.Equals(candidate.RuleId, entry.RuleId, StringComparison.Ordinal))
                continue;
            if (!string.Equals(candidate.File, entry.File, StringComparison.OrdinalIgnoreCase))
                continue;
            if (!SymbolMatches(candidate.Symbol, entry.Symbol))
                continue;
            if (candidate.ExpressionContains != null &&
                !entry.CurrentExpression.Contains(candidate.ExpressionContains, StringComparison.Ordinal))
                continue;
            if (candidate.MaxCount.HasValue && candidate.MatchedCount >= candidate.MaxCount.Value)
            {
                if (cappedMatch == null) cappedMatch = candidate;
                continue;
            }
            return candidate;
        }
        if (cappedMatch != null) cappedMatch.OverCount++;
        return null;
    }

    internal static void EvaluateAllowlist(
        List<AllowlistEntry> allowlist,
        List<RegistryEntry> entries,
        out int mustPurgeCount,
        out int safeAllowlistCount,
        out int unallowlistedViolations,
        out List<string> maxCountMessages)
    {
        mustPurgeCount = 0;
        safeAllowlistCount = 0;
        unallowlistedViolations = 0;
        maxCountMessages = new List<string>();

        for (int i = 0; i < entries.Count; i++)
        {
            RegistryEntry entry = entries[i];
            AllowlistEntry? match = FindMatchingAllowlistEntry(allowlist, entry);
            if (match != null)
            {
                match.MatchedCount++;
                entry.AllowlistTicket = match.Ticket;
                entry.AllowlistReason = match.Reason;
                if (entry.Classification == "MUST_PURGE")
                {
                    entry.Classification = "ALLOWLISTED_DEBT";
                    entry.Status = "OPEN";
                    entry.VerifiedBy = match.Ticket;
                    mustPurgeCount++;
                }
                else
                {
                    entry.Status = "ALLOWLISTED_PERMANENT";
                    entry.VerifiedBy = match.Ticket;
                    safeAllowlistCount++;
                }
                continue;
            }

            if (entry.Classification == "MUST_PURGE")
            {
                mustPurgeCount++;
                unallowlistedViolations++;
            }
            else
            {
                safeAllowlistCount++;
            }
        }

        for (int i = 0; i < allowlist.Count; i++)
        {
            AllowlistEntry a = allowlist[i];
            if (a.OverCount > 0 && a.MaxCount.HasValue)
            {
                maxCountMessages.Add(
                    $"MAXCOUNT EXCEEDED [{a.RuleId}] {a.File} ({a.Symbol}) maxCount={a.MaxCount.Value} extra={a.OverCount} ticket={a.Ticket}");
            }
        }
    }

    private static bool TestDomainAndAllowlistPinning(out string? error)
    {
        string[] mustNotBePlatform =
        {
            "src/HumankindArena.CliHost/Panels/V065FollowupRenderFacts.Helpers.cs",
            "src/HumankindArena.Orchestrator/Tools/Simulation/StateDiffVerifier.cs",
            "src/HumankindArena.CliHost/Panels/V065RenderFacts.cs",
            "src/HumankindArena.CliHost/Panels/LateWarTelemetryPanels.cs",
            "src/HumankindLLMBridge/Extractors/SettlementSpawnFacts.cs"
        };
        for (int i = 0; i < mustNotBePlatform.Length; i++)
        {
            string dom = ClassifyDomain(mustNotBePlatform[i]);
            if (dom == "Platform")
            {
                error = $"ClassifyDomain misclassified '{mustNotBePlatform[i]}' as Platform.";
                return false;
            }
        }

        var pinned = new List<AllowlistEntry>
        {
            new()
            {
                RuleId = "MP-NEG1-COALESCE",
                File = "src/Test/Sample.cs",
                Symbol = "Sample.M",
                Reason = "pin test",
                Owner = "Alpha",
                Ticket = "MR-07",
                ExpiresOrPermanent = "2027-01-31",
                MaxCount = 1,
                ExpressionContains = "x ?? -1"
            }
        };
        var siteEntries = new List<RegistryEntry>
        {
            new() { RuleId = "MP-NEG1-COALESCE", File = "src/Test/Sample.cs", Symbol = "Sample.M", Classification = "MUST_PURGE", CurrentExpression = "x ?? -1" },
            new() { RuleId = "MP-NEG1-COALESCE", File = "src/Test/Sample.cs", Symbol = "Sample.M", Classification = "MUST_PURGE", CurrentExpression = "x ?? -1" },
            new() { RuleId = "MP-NEG1-COALESCE", File = "src/Test/Sample.cs", Symbol = "Sample.M", Classification = "MUST_PURGE", CurrentExpression = "y ?? -1" }
        };
        EvaluateAllowlist(pinned, siteEntries, out _, out _, out int unallowlisted, out List<string> overMsgs);
        if (unallowlisted != 2 || overMsgs.Count != 1)
        {
            error = $"Allowlist maxCount/expressionContains pinning failed (unallowlisted={unallowlisted}, over={overMsgs.Count}).";
            return false;
        }
        error = null;
        return true;
    }

    internal static bool SymbolMatches(string allowlistSymbol, string siteSymbol)
    {
        if (allowlistSymbol == "*") return true;
        if (string.Equals(allowlistSymbol, siteSymbol, StringComparison.Ordinal)) return true;
        if (siteSymbol.EndsWith("." + allowlistSymbol, StringComparison.Ordinal)) return true;
        return false;
    }

    internal static List<AllowlistEntry> GetStaleAllowlistEntries(List<AllowlistEntry> allowlist)
    {
        var stale = new List<AllowlistEntry>();
        for (int i = 0; i < allowlist.Count; i++)
        {
            if (allowlist[i].MatchedCount == 0)
                stale.Add(allowlist[i]);
        }
        return stale;
    }

    internal static string NormalizeRelativePath(string path)
    {
        string normalized = path.Trim().Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal))
            normalized = normalized.Substring(2);
        return normalized;
    }

    private static bool TryReadRequiredString(
        JsonElement obj,
        string propertyName,
        int index,
        out string value,
        out string? error)
    {
        value = "";
        error = null;
        if (!obj.TryGetProperty(propertyName, out JsonElement el) || el.ValueKind != JsonValueKind.String)
        {
            error = $"Allowlist entries[{index}] is missing required string field '{propertyName}'.";
            return false;
        }
        string? text = el.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            error = $"Allowlist entries[{index}].{propertyName} must be non-empty.";
            return false;
        }
        value = text.Trim();
        return true;
    }

    private static bool TryScanPythonFiles(string root, out List<RegistryEntry> list, out string? error)
    {
        list = new List<RegistryEntry>();
        error = null;
        try
        {
            int retainedCount = 0;
            foreach (string rel in new[] { "scripts", Path.Combine("tools", "Observer"), Path.Combine("tools", "PlayerDataAudit"), Path.Combine("tools", "ScenarioBank") })
            {
                string dir = Path.Combine(root, rel);
                if (Directory.Exists(dir))
                    retainedCount += Directory.EnumerateFiles(dir, "*.py", SearchOption.AllDirectories).Count();
            }
            if (retainedCount > 0)
            {
                error = $"[DEPRECATED] --include-python: Python AST subprocess retired; expected 0 retained .py files post-cutover, found {retainedCount}.";
                return false;
            }
            Console.Error.WriteLine("[DEPRECATED] --include-python: Python AST subprocess retired in SR-25 (0 retained .py files post-cutover).");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"Failed verifying zero Python files during deprecated --include-python scan: {ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    private static void WriteJsonReport(
        string outPath,
        string version,
        string mode,
        List<RegistryEntry> entries,
        int mustPurgeCount,
        int safeAllowlistCount,
        int dtoPropSentinelCount,
        int silentCatchCount,
        int unallowlistedViolations,
        int staleAllowlistCount)
    {
        string? dir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var countsByLayer = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (IGrouping<string, RegistryEntry> g in entries.GroupBy(e => e.Layer, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            countsByLayer[g.Key] = new
            {
                mustPurge = g.Count(e => e.Classification == "MUST_PURGE" || e.Classification == "ALLOWLISTED_DEBT"),
                safeAllowlist = g.Count(e => e.Classification == "SAFE_ALLOWLIST"),
                dtoNeg1 = g.Count(e => e.PatternKind == "DtoPropNeg1"),
                silentCatch = g.Count(e => e.RuleId == "MP-EMPTY-CATCH")
            };
        }

        var countsByRuleId = new SortedDictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < entries.Count; i++)
        {
            string r = entries[i].RuleId;
            countsByRuleId[r] = countsByRuleId.TryGetValue(r, out int c) ? c + 1 : 1;
        }

        var payload = new
        {
            schemaVersion = RegistrySchemaVersion,
            arenaReleaseVersion = version,
            mode,
            generatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            summary = new
            {
                totalSitesScanned = entries.Count,
                mustPurgeCount,
                safeAllowlistCount,
                dtoPropSentinelCount,
                silentCatchCount,
                unallowlistedViolationCount = unallowlistedViolations,
                staleAllowlistEntryCount = staleAllowlistCount,
                countsByLayer,
                countsByRuleId
            },
            entries = entries.Select(e => new
            {
                id = e.Id,
                domain = e.Domain,
                layer = e.Layer,
                file = e.File,
                line = e.Line,
                column = e.Column,
                symbol = e.Symbol,
                dtoType = e.DtoType,
                dtoField = e.DtoField,
                nativeSource = e.NativeSource,
                patternKind = e.PatternKind,
                ruleId = e.RuleId,
                classification = e.Classification,
                allowlistTicket = e.AllowlistTicket,
                allowlistReason = e.AllowlistReason,
                currentExpression = e.CurrentExpression,
                nullSemantics = e.NullSemantics,
                fowSafetyImpact = e.FowSafetyImpact,
                replacementTypeOrFix = e.ReplacementTypeOrFix,
                testImpact = e.TestImpact,
                status = e.Status,
                verifiedBy = e.VerifiedBy
            }).ToArray()
        };

        var options = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(outPath, JsonSerializer.Serialize(payload, options), new UTF8Encoding(false));
    }

    private static void WriteCsvReport(string outPath, List<RegistryEntry> entries)
    {
        string? dir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using var writer = new StreamWriter(outPath, false, new UTF8Encoding(false));
        writer.WriteLine("id,domain,layer,file,line,column,symbol,dtoType,dtoField,nativeSource,patternKind,ruleId,classification,allowlistTicket,allowlistReason,currentExpression,nullSemantics,fowSafetyImpact,replacementTypeOrFix,testImpact,status,verifiedBy");
        for (int i = 0; i < entries.Count; i++)
        {
            RegistryEntry e = entries[i];
            string[] cols =
            {
                e.Id, e.Domain, e.Layer, e.File,
                e.Line.ToString(CultureInfo.InvariantCulture),
                e.Column.ToString(CultureInfo.InvariantCulture),
                e.Symbol, e.DtoType ?? "", e.DtoField ?? "", e.NativeSource ?? "",
                e.PatternKind, e.RuleId, e.Classification,
                e.AllowlistTicket ?? "", e.AllowlistReason ?? "",
                e.CurrentExpression, e.NullSemantics, e.FowSafetyImpact,
                e.ReplacementTypeOrFix, e.TestImpact, e.Status, e.VerifiedBy
            };
            writer.WriteLine(string.Join(",", cols.Select(EscapeCsv)));
        }
    }

    private static string EscapeCsv(string input)
    {
        if (input.Length > 0 && "=+-@".IndexOf(input[0]) >= 0)
            input = "'" + input;
        return "\"" + input.Replace("\"", "\"\"") + "\"";
    }

    private static int CompareEntries(RegistryEntry a, RegistryEntry b)
    {
        int cmp = string.Compare(a.Domain, b.Domain, StringComparison.Ordinal);
        if (cmp != 0) return cmp;
        cmp = string.Compare(a.Layer, b.Layer, StringComparison.Ordinal);
        if (cmp != 0) return cmp;
        cmp = string.Compare(a.File, b.File, StringComparison.Ordinal);
        if (cmp != 0) return cmp;
        cmp = a.Line.CompareTo(b.Line);
        if (cmp != 0) return cmp;
        cmp = a.Column.CompareTo(b.Column);
        if (cmp != 0) return cmp;
        cmp = string.Compare(a.RuleId, b.RuleId, StringComparison.Ordinal);
        if (cmp != 0) return cmp;
        return string.Compare(a.CurrentExpression, b.CurrentExpression, StringComparison.Ordinal);
    }

    private static string ReadArenaReleaseVersion(string root)
    {
        string propsPath = Path.Combine(root, "Directory.Build.props");
        if (!File.Exists(propsPath)) return "unknown";
        try
        {
            XDocument doc = XDocument.Load(propsPath);
            string? value = doc.Descendants()
                .FirstOrDefault(e => string.Equals(e.Name.LocalName, "ArenaReleaseVersion", StringComparison.Ordinal))
                ?.Value?.Trim();
            return string.IsNullOrEmpty(value) ? "unknown" : value;
        }
        catch
        {
            return "unknown";
        }
    }

    private static ExpressionSyntax UnwrapParens(ExpressionSyntax expr)
    {
        while (expr is ParenthesizedExpressionSyntax p)
            expr = p.Expression;
        return expr;
    }

    private static bool IsEmptyStringExpr(ExpressionSyntax expr)
    {
        if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
            return lit.Token.ValueText.Length == 0;
        if (expr is InterpolatedStringExpressionSyntax interp)
            return interp.Contents.Count == 0;
        string text = expr.ToString().Trim();
        return text == "string.Empty" || text == "String.Empty";
    }

    private static bool IsEmptyCollectionExpr(ExpressionSyntax expr)
    {
        if (expr.Kind().ToString() == "CollectionExpression")
            return expr.ToString().Trim() == "[]";
        if (expr is ObjectCreationExpressionSyntax oc && (oc.ArgumentList == null || oc.ArgumentList.Arguments.Count == 0))
        {
            string typeName = oc.Type.ToString();
            return typeName.Contains("List<", StringComparison.Ordinal) ||
                   typeName.Contains("Dictionary<", StringComparison.Ordinal) ||
                   typeName.Contains("HashSet<", StringComparison.Ordinal) ||
                   typeName.Contains("SortedSet<", StringComparison.Ordinal) ||
                   typeName.Contains("SortedDictionary<", StringComparison.Ordinal) ||
                   typeName.Contains("Queue<", StringComparison.Ordinal) ||
                   typeName.Contains("Stack<", StringComparison.Ordinal) ||
                   typeName.Contains("Collection<", StringComparison.Ordinal);
        }
        if (expr.Kind().ToString() == "ImplicitObjectCreationExpression")
            return expr.ToString().Contains("()", StringComparison.Ordinal);
        string text = expr.ToString().Trim();
        return text.StartsWith("Array.Empty<", StringComparison.Ordinal) ||
               text.StartsWith("Enumerable.Empty<", StringComparison.Ordinal);
    }

    private static bool IsNumericLiteral(ExpressionSyntax expr)
    {
        if (expr is PrefixUnaryExpressionSyntax pu && pu.IsKind(SyntaxKind.UnaryMinusExpression))
            expr = UnwrapParens(pu.Operand);
        return expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.NumericLiteralExpression);
    }

    private static bool IsZeroLiteral(ExpressionSyntax expr)
    {
        if (expr is PrefixUnaryExpressionSyntax pu && pu.IsKind(SyntaxKind.UnaryMinusExpression))
            expr = UnwrapParens(pu.Operand);
        if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.NumericLiteralExpression))
        {
            return lit.Token.Value switch
            {
                int v => v == 0,
                uint v => v == 0u,
                long v => v == 0L,
                ulong v => v == 0UL,
                float v => v == 0f,
                double v => v == 0d,
                decimal v => v == 0m,
                _ => false
            };
        }
        return false;
    }

    private static bool IsNegOneLiteral(ExpressionSyntax expr)
    {
        expr = UnwrapParens(expr);
        if (expr is PrefixUnaryExpressionSyntax pu && pu.IsKind(SyntaxKind.UnaryMinusExpression) &&
            UnwrapParens(pu.Operand) is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.NumericLiteralExpression))
        {
            return lit.Token.Value switch
            {
                int v => v == 1,
                long v => v == 1L,
                float v => v == 1f,
                double v => v == 1d,
                decimal v => v == 1m,
                _ => false
            };
        }
        return false;
    }

    private static bool IsSentinelLiteral(ExpressionSyntax expr)
    {
        if (expr is MemberAccessExpressionSyntax ma && SentinelConstNames.Contains(ma.Name.Identifier.ValueText))
        {
            string left = ma.Expression.ToString().Trim();
            return left == "int" || left == "Int32" || left == "long" || left == "Int64" ||
                   left == "ulong" || left == "UInt64" || left == "float" || left == "Single" ||
                   left == "double" || left == "Double";
        }
        return false;
    }

    private static bool IsSafePredicateCall(ExpressionSyntax left)
    {
        if (left is ConditionalAccessExpressionSyntax ca && ca.WhenNotNull is InvocationExpressionSyntax inv)
        {
            string? name = GetInvokedMethodName(inv);
            return name != null && SafePredicateMethods.Contains(name);
        }
        return false;
    }

    private static bool IsBoundsLengthCheck(SyntaxNode node, ExpressionSyntax left)
    {
        string leaf = GetLeafIdentifier(left);
        if (leaf != "Length" && leaf != "Count") return false;
        if (left.ToString().Contains("Content?.Length", StringComparison.Ordinal)) return true;
        SyntaxNode? current = node.Parent;
        while (current is ParenthesizedExpressionSyntax) current = current.Parent;
        if (current is BinaryExpressionSyntax bin &&
            (bin.IsKind(SyntaxKind.LessThanExpression) || bin.IsKind(SyntaxKind.LessThanOrEqualExpression) ||
             bin.IsKind(SyntaxKind.GreaterThanExpression) || bin.IsKind(SyntaxKind.GreaterThanOrEqualExpression)))
        {
            if (leaf == "Length") return true;
            string owner = GetPenultimateIdentifier(left);
            if (!GameplayCollectionProps.Contains(owner)) return true;
        }
        if (current is ArgumentSyntax arg && arg.Parent is ArgumentListSyntax al &&
            al.Parent is InvocationExpressionSyntax inv && inv.Expression.ToString().EndsWith("Math.Min", StringComparison.Ordinal))
            return true;
        return false;
    }

    private static bool IsGuidZeroCoalesce(SyntaxNode node, ExpressionSyntax left, ExpressionSyntax right)
    {
        string leaf = GetLeafIdentifier(left);
        bool isGuidLeaf = leaf.EndsWith("Guid", StringComparison.OrdinalIgnoreCase);
        bool isUnsignedZero = right is LiteralExpressionSyntax lit && lit.Token.Value is ulong or long or uint;
        if (isGuidLeaf && (isUnsignedZero || IsZeroLiteral(right))) return true;
        if (isUnsignedZero)
        {
            string parentText = node.Parent?.Parent?.ToString() ?? "";
            if (parentText.Contains("GroupBy(", StringComparison.Ordinal) || parentText.Contains(".CompareTo(", StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool IsMethodParameter(SyntaxNode node, ExpressionSyntax left)
    {
        if (left is IdentifierNameSyntax id)
        {
            BaseMethodDeclarationSyntax? method = node.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
            if (method == null) return false;
            string name = id.Identifier.ValueText;
            for (int i = 0; i < method.ParameterList.Parameters.Count; i++)
                if (method.ParameterList.Parameters[i].Identifier.ValueText == name)
                    return true;
        }
        return false;
    }

    private static bool IsCollectionCountCoalesce(ExpressionSyntax left)
    {
        if (left is ConditionalAccessExpressionSyntax)
        {
            string leaf = GetLeafIdentifier(left);
            return leaf == "Count" || leaf == "Length";
        }
        return false;
    }

    private static bool IsInsideMathClampFirstArg(SyntaxNode node)
    {
        if (node.Parent is ArgumentSyntax arg && arg.Parent is ArgumentListSyntax list &&
            list.Arguments.Count > 0 && ReferenceEquals(list.Arguments[0], arg) &&
            list.Parent is InvocationExpressionSyntax inv)
            return inv.Expression.ToString().EndsWith("Math.Clamp", StringComparison.Ordinal);
        return false;
    }

    private static bool IsInsideHistogramIncrement(InvocationExpressionSyntax node)
    {
        return node.Parent is BinaryExpressionSyntax bin && bin.IsKind(SyntaxKind.AddExpression) &&
               bin.Right is LiteralExpressionSyntax lit && lit.Token.Value is int v && v == 1;
    }

    private static string? GetInvokedMethodName(InvocationExpressionSyntax node)
    {
        if (node.Expression is MemberAccessExpressionSyntax ma) return ma.Name.Identifier.ValueText;
        if (node.Expression is MemberBindingExpressionSyntax mb) return mb.Name.Identifier.ValueText;
        return null;
    }

    private static string GetReceiverLeafName(ExpressionSyntax expr)
    {
        if (expr is MemberAccessExpressionSyntax ma) return GetLeafIdentifier(ma.Expression);
        return "";
    }

    private static string GetLeafIdentifier(ExpressionSyntax expr)
    {
        expr = UnwrapParens(expr);
        if (expr is ConditionalAccessExpressionSyntax ca) return GetLeafIdentifier(ca.WhenNotNull);
        if (expr is MemberAccessExpressionSyntax ma) return ma.Name.Identifier.ValueText;
        if (expr is MemberBindingExpressionSyntax mb) return mb.Name.Identifier.ValueText;
        if (expr is IdentifierNameSyntax id) return id.Identifier.ValueText;
        return "";
    }

    private static string GetPenultimateIdentifier(ExpressionSyntax expr)
    {
        expr = UnwrapParens(expr);
        if (expr is ConditionalAccessExpressionSyntax ca) return GetLeafIdentifier(ca.Expression);
        if (expr is MemberAccessExpressionSyntax ma) return GetLeafIdentifier(ma.Expression);
        return "";
    }

    private static string? ExtractIncrementTargetName(ExpressionSyntax expr)
    {
        if (expr is PostfixUnaryExpressionSyntax post &&
            (post.IsKind(SyntaxKind.PostIncrementExpression) || post.IsKind(SyntaxKind.PostDecrementExpression)))
            return GetLeafIdentifier(post.Operand);
        if (expr is PrefixUnaryExpressionSyntax pre &&
            (pre.IsKind(SyntaxKind.PreIncrementExpression) || pre.IsKind(SyntaxKind.PreDecrementExpression)))
            return GetLeafIdentifier(pre.Operand);
        return null;
    }

    private static bool HasNativeSentinelAttribute(SyntaxList<AttributeListSyntax> lists)
    {
        for (int i = 0; i < lists.Count; i++)
        {
            SeparatedSyntaxList<AttributeSyntax> attrs = lists[i].Attributes;
            for (int j = 0; j < attrs.Count; j++)
            {
                string name = attrs[j].Name.ToString();
                if (name == "NativeSentinel" || name == "NativeSentinelAttribute" ||
                    name.EndsWith(".NativeSentinel", StringComparison.Ordinal) ||
                    name.EndsWith(".NativeSentinelAttribute", StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    private static bool HasNativeSentinelDoc(SyntaxNode node)
    {
        return node.GetLeadingTrivia().ToFullString().Contains("@native-sentinel", StringComparison.Ordinal);
    }

    private static string GetEnclosingTypeName(SyntaxNode node)
    {
        BaseTypeDeclarationSyntax? type = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault();
        return type != null ? type.Identifier.ValueText : "";
    }

    private static string GetEnclosingSymbol(SyntaxNode node)
    {
        string typeName = GetEnclosingTypeName(node);
        string memberName = "";
        MethodDeclarationSyntax? md = node.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (md != null) memberName = md.Identifier.ValueText;
        else if (node.Ancestors().OfType<ConstructorDeclarationSyntax>().Any()) memberName = ".ctor";
        else
        {
            PropertyDeclarationSyntax? pd = node.Ancestors().OfType<PropertyDeclarationSyntax>().FirstOrDefault();
            if (pd != null) memberName = pd.Identifier.ValueText;
        }
        if (string.IsNullOrEmpty(typeName)) return memberName;
        return string.IsNullOrEmpty(memberName) ? typeName : typeName + "." + memberName;
    }

    private static string CollapseWhitespace(string text)
    {
        var sb = new StringBuilder(text.Length);
        bool inWs = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c))
            {
                if (!inWs) { sb.Append(' '); inWs = true; }
            }
            else
            {
                sb.Append(c);
                inWs = false;
            }
        }
        return sb.ToString().Trim();
    }
}
