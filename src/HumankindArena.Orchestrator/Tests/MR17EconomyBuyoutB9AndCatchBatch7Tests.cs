using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-17 Alpha verification suite:
/// 1) MergeCityOptionDto.UsesMoneySpeedMultiplierOnInfluence defaults null &amp; extractors populate from live B9 helper
///    (mirrors MergeCityQuoteRules.ShouldWarnMergeCityB9 without cross-project PlayerRules reference in Bridge)
/// 2) SandboxLegalityAccess.TryGetSettlementL1Facts resets facts.Valid = false and clears partial collections on catch
/// 3) SettlementAndEconomyOrders emits explicit QuotedCostMismatch (copied to [ThreadStatic] checkIssue on caller thread)
///    when native legality is "None" and nativeCost.Value != quoted.Value in merge_city &amp; buy_neighbour_territory
/// 4) OrderChangeWorkplacePopulation is never constructed in Bridge Orders/ and stays diagnostics-only;
///    DepositOrders enforces IsDirectBuyoutChannelAllowedOnLiveSettlement &amp; IsPositionable match on both branches
/// 5) Bridge MP-EMPTY-CATCH Batch #7 (32 entries / 37 sites -> CaptureDiagnostics.Unavailable()),
///    line caps, LF/CRLF preservation, and net472 C# 7.3 hygiene
/// </summary>
public static class MR17EconomyBuyoutB9AndCatchBatch7Tests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR17-Alpha assertion failed: " + message);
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

        static string ExtractSlice(string source, string startMarker, string endMarker)
        {
            int start = source.IndexOf(startMarker, StringComparison.Ordinal);
            Assert(start >= 0, $"Could not locate start marker '{startMarker}'.");
            int end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
            Assert(end > start, $"Could not locate end marker '{endMarker}' after '{startMarker}'.");
            return source.Substring(start, end - start);
        }

        static bool HasSilentCatch(string rawSource)
        {
            string noComments = Regex.Replace(rawSource, @"//[^\r\n]*|/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            var silent = new Regex(
                @"catch(?:\s*\([^)]*\))?\s*\{\s*(?:return(?:\s+(?:null|false|true))?\s*;|continue\s*;|break\s*;)?\s*\}",
                RegexOptions.Singleline);
            return silent.IsMatch(noComments);
        }

        run("MR17-Alpha-1: MergeCityOptionDto.UsesMoneySpeedMultiplierOnInfluence defaults null and extractors populate live B9 flag fail-closed", () =>
        {
            var dto = new MergeCityOptionDto();
            Assert(dto.UsesMoneySpeedMultiplierOnInfluence == null,
                "MergeCityOptionDto.UsesMoneySpeedMultiplierOnInfluence must default to null (fail-closed unknown).");

            var roundTripTrue = JsonSerializer.Deserialize<MergeCityOptionDto>(
                JsonSerializer.Serialize(new MergeCityOptionDto { UsesMoneySpeedMultiplierOnInfluence = true }));
            var roundTripFalse = JsonSerializer.Deserialize<MergeCityOptionDto>(
                JsonSerializer.Serialize(new MergeCityOptionDto { UsesMoneySpeedMultiplierOnInfluence = false }));
            var roundTripNull = JsonSerializer.Deserialize<MergeCityOptionDto>(
                JsonSerializer.Serialize(new MergeCityOptionDto { UsesMoneySpeedMultiplierOnInfluence = null }));
            Assert(roundTripTrue?.UsesMoneySpeedMultiplierOnInfluence == true &&
                   roundTripFalse?.UsesMoneySpeedMultiplierOnInfluence == false &&
                   roundTripNull?.UsesMoneySpeedMultiplierOnInfluence == null,
                "MergeCityOptionDto.UsesMoneySpeedMultiplierOnInfluence must round-trip true/false/null.");

            Assert(MergeCityQuoteRules.BuyOutpostWithMoneyFlag == 2097152UL &&
                   MergeCityQuoteRules.ShouldWarnMergeCityB9(false, 2.0m, 0.5m) &&
                   !MergeCityQuoteRules.ShouldWarnMergeCityB9(true, 2.0m, 0.5m) &&
                   !MergeCityQuoteRules.ShouldWarnMergeCityB9(false, 1.0m, 1.0m) &&
                   !MergeCityQuoteRules.ShouldWarnMergeCityB9(false, null, 1.0m),
                "MergeCityQuoteRules raw flag and truth table must remain intact.");

            string root = FindRepoRoot();
            string expansion = ReadRepo(root, "src/HumankindLLMBridge/Extractors/SettlementExpansion.cs");
            string mapExt = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            string helperBody = ExtractSlice(
                expansion,
                "internal static bool? ReadUsesMoneySpeedMultiplierOnInfluence(object liveOwner)",
                "// The city, camp and territory arguments");

            Assert(expansion.Contains("CurrentGameSpeedDefinition", StringComparison.Ordinal) &&
                   helperBody.Contains("EmpireMiscFlags.BuyOutpostWithMoney", StringComparison.Ordinal) &&
                   helperBody.Contains("FiCurrentGameSpeedDef", StringComparison.Ordinal) &&
                   helperBody.Contains("def.MoneyInstantCostMultiplier", StringComparison.Ordinal) &&
                   helperBody.Contains("def.InfluenceInstantCostMultiplier", StringComparison.Ordinal) &&
                   helperBody.Contains("!moneyMult.HasValue || !influenceMult.HasValue", StringComparison.Ordinal) &&
                   helperBody.Contains("return !usesMoney && moneyMult.Value != influenceMult.Value;", StringComparison.Ordinal) &&
                   helperBody.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal) &&
                   helperBody.Contains("return null;", StringComparison.Ordinal),
                "ReadUsesMoneySpeedMultiplierOnInfluence must read live MiscFlags & GameSpeed multipliers and fail closed to null.");

            // Bridge compiles BridgeGuard/ only (never PlayerRules/), so Bridge files must not reference MergeCityQuoteRules in code.
            string expansionCode = StripCommentsAndStrings(expansion);
            string mapCode = StripCommentsAndStrings(mapExt);
            Assert(!expansionCode.Contains("MergeCityQuoteRules", StringComparison.Ordinal) &&
                   !mapCode.Contains("MergeCityQuoteRules", StringComparison.Ordinal),
                "HumankindLLMBridge must not reference PlayerRules.MergeCityQuoteRules (excluded from HumankindLLMBridge.csproj).");

            Assert(expansionCode.Contains("UsesMoneySpeedMultiplierOnInfluence=ReadUsesMoneySpeedMultiplierOnInfluence(owner)", StringComparison.Ordinal) ||
                   Regex.IsMatch(expansionCode, @"UsesMoneySpeedMultiplierOnInfluence\s*=\s*ReadUsesMoneySpeedMultiplierOnInfluence\s*\(\s*owner\s*\)"),
                "SettlementExpansion.SupplementCityAdjacencies must populate UsesMoneySpeedMultiplierOnInfluence from ReadUsesMoneySpeedMultiplierOnInfluence(owner).");
            Assert(Regex.IsMatch(mapCode, @"UsesMoneySpeedMultiplierOnInfluence\s*=\s*SettlementExpansion\.ReadUsesMoneySpeedMultiplierOnInfluence\s*\(\s*owner\s*\)"),
                "MapAndSettlementExtractor must populate UsesMoneySpeedMultiplierOnInfluence from SettlementExpansion.ReadUsesMoneySpeedMultiplierOnInfluence(owner).");
        });

        run("MR17-Alpha-2: SandboxLegalityAccess.TryGetSettlementL1Facts resets facts.Valid = false and clears partial collections on catch", () =>
        {
            string root = FindRepoRoot();
            string legality = ReadRepo(root, "src/HumankindLLMBridge/SandboxLegalityAccess.cs");
            string methodBody = ExtractSlice(
                legality,
                "public static SettlementL1Facts TryGetSettlementL1Facts(",
                "private static AvailableConstructionL1Facts BuildAvailableConstructionFacts(");

            int catchIdx = methodBody.LastIndexOf("catch", StringComparison.Ordinal);
            Assert(catchIdx > 0, "TryGetSettlementL1Facts must retain its mid-read catch block.");
            string catchBlock = methodBody.Substring(catchIdx);
            Assert(catchBlock.Contains("facts.Valid = false;", StringComparison.Ordinal) &&
                   catchBlock.Contains("facts.WorkplacePriorityOrder.Clear();", StringComparison.Ordinal) &&
                   catchBlock.Contains("facts.AvailableConstructions.Clear();", StringComparison.Ordinal) &&
                   catchBlock.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal) &&
                   !catchBlock.Contains("Fail-open", StringComparison.OrdinalIgnoreCase),
                "TryGetSettlementL1Facts catch block must reset facts.Valid = false, clear partial collections, and emit CaptureDiagnostics.Unavailable().");
        });

        run("MR17-Alpha-3: merge_city and buy_neighbour_territory emit explicit QuotedCostMismatch on stale native price across thread boundary", () =>
        {
            string root = FindRepoRoot();
            string orders = ReadRepo(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs");
            string mergeBody = ExtractSlice(orders, "case \"merge_city\":", "case \"buy_neighbour_territory\":");
            string buyBody = ExtractSlice(orders, "case \"buy_neighbour_territory\":", "case \"liberate_settlement\":");

            foreach (var pair in new[] { ("merge_city", mergeBody), ("buy_neighbour_territory", buyBody) })
            {
                string body = pair.Item2;
                Assert(body.Contains("string issue = null;", StringComparison.Ordinal) &&
                       body.Contains("if (!quoted.HasValue || (nativeCost.HasValue && nativeCost.Value == quoted.Value))", StringComparison.Ordinal) &&
                       body.Contains("if (nativeCost.HasValue) issue = \"QuotedCostMismatch\";", StringComparison.Ordinal) &&
                       body.Contains("if (!currentOk && issue != null && insideOrderCheck) checkIssue = issue;", StringComparison.Ordinal),
                    $"{pair.Item1} must capture QuotedCostMismatch inside the sync lambda and assign [ThreadStatic] checkIssue on the calling thread.");
                string code = StripCommentsAndStrings(body);
                Assert(!code.Contains("InfluenceInstantCostMultiplier", StringComparison.Ordinal) &&
                       !code.Contains("MoneyInstantCostMultiplier", StringComparison.Ordinal),
                    $"{pair.Item1} must never recompute native quotes with instant-cost multipliers.");
            }
        });

        run("MR17-Alpha-4: OrderChangeWorkplacePopulation is never constructed in player Orders/ and DepositOrders tightens positionable check", () =>
        {
            string root = FindRepoRoot();
            string ordersDir = Path.Combine(root, "src", "HumankindLLMBridge", "Orders");
            foreach (string file in Directory.GetFiles(ordersDir, "*.cs", SearchOption.AllDirectories))
            {
                string code = StripCommentsAndStrings(File.ReadAllText(file));
                Assert(!code.Contains("OrderChangeWorkplacePopulation", StringComparison.Ordinal),
                    $"AI-only OrderChangeWorkplacePopulation must never appear in player order path {Path.GetFileName(file)}.");
            }

            string diag = ReadRepo(root, "src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs");
            Assert(diag.Contains("NativeOrders17.md:17", StringComparison.Ordinal) &&
                   diag.Contains("AI-only", StringComparison.Ordinal) &&
                   diag.Contains("case OrderChangeWorkplacePopulation changePop:", StringComparison.Ordinal),
                "SandboxOrderDiagnostics.CityAndEconomy.cs must keep OrderChangeWorkplacePopulation diagnostics-only and cite NativeOrders17.md:17.");

            string deposit = ReadRepo(root, "src/HumankindLLMBridge/Orders/DepositOrders.cs");
            int posChecks = Regex.Matches(StripCommentsAndStrings(deposit), @"IsPositionable\s*!=\s*\(\s*tile\s*>=\s*0\s*\)").Count;
            int gateChecks = Regex.Matches(StripCommentsAndStrings(deposit), @"IsDirectBuyoutChannelAllowedOnLiveSettlement\s*\(").Count;
            Assert(posChecks >= 2 && gateChecks >= 2,
                $"DepositOrders.cs must enforce IsPositionable != (tile >= 0) and IsDirectBuyoutChannelAllowedOnLiveSettlement on both review/non-review paths (got pos={posChecks}, gate={gateChecks}).");
        });

        run("MR17-Alpha-5: Batch #7 (32 entries / 37 sites) clears all silent catches, obeys line caps, preserves LF/CRLF, and stays C# 7.3 / net472 clean", () =>
        {
            string root = FindRepoRoot();
            var batch7 = new (string Rel, int MinCalls)[]
            {
                ("src/HumankindLLMBridge/DefinitionEvaluationHelpers.cs", 4),
                ("src/HumankindLLMBridge/DefinitionInspector.Society.cs", 6),
                ("src/HumankindLLMBridge/Extractors/OccupiedCityFacts.cs", 5),
                ("src/HumankindLLMBridge/Extractors/ViewerTradeNetwork.cs", 4),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.PropertyDetails.cs", 5),
                ("src/HumankindLLMBridge/Orders/OwnDisbandObserver.cs", 4),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.ProjectPopulation.cs", 12),
                ("src/HumankindLLMBridge/TurnNotificationExtractor.cs", 5)
            };
            foreach (var item in batch7)
            {
                string raw = ReadRepo(root, item.Rel);
                int cdCount = Regex.Matches(raw, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count;
                Assert(cdCount >= item.MinCalls, $"{item.Rel} expected >= {item.MinCalls} CaptureDiagnostics.Unavailable() calls, got {cdCount}.");
                Assert(!HasSilentCatch(raw), $"{item.Rel} still contains a silent/empty catch block.");
            }

            var hygiene = new (string Rel, int MaxLines, bool ExpectCrlf, bool StrictCs73)[]
            {
                ("src/HumankindArena.Contracts/SettlementStateModels.cs", 1000, false, true),
                ("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs", 959, true, true),
                ("src/HumankindLLMBridge/Extractors/SettlementExpansion.cs", 970, false, true),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.cs", 950, true, true),
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 960, true, true),
                ("src/HumankindLLMBridge/Orders/DepositOrders.cs", 960, false, true),
                ("src/HumankindLLMBridge/SandboxOrderDiagnostics.CityAndEconomy.cs", 960, false, true),
                ("src/HumankindLLMBridge/DefinitionEvaluationHelpers.cs", 960, false, true),
                ("src/HumankindLLMBridge/DefinitionInspector.Society.cs", 850, false, true),
                ("src/HumankindLLMBridge/Extractors/OccupiedCityFacts.cs", 900, false, true),
                ("src/HumankindLLMBridge/Extractors/ViewerTradeNetwork.cs", 960, false, true),
                ("src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.PropertyDetails.cs", 960, false, true),
                ("src/HumankindLLMBridge/Orders/OwnDisbandObserver.cs", 960, false, true),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.ProjectPopulation.cs", 960, false, true),
                ("src/HumankindLLMBridge/TurnNotificationExtractor.cs", 960, false, true),
                ("src/HumankindArena.Orchestrator/Tests/MR17EconomyBuyoutB9AndCatchBatch7Tests.cs", 1000, false, false)
            };
            foreach (var h in hygiene)
            {
                string raw = ReadRepo(root, h.Rel);
                bool hasCr = raw.Contains('\r');
                Assert(hasCr == h.ExpectCrlf, $"{h.Rel} line-ending mismatch (expected CRLF={h.ExpectCrlf}, hasCR={hasCr}).");
                int lines = raw.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Length;
                Assert(lines <= h.MaxLines, $"{h.Rel} exceeds cap {h.MaxLines} (got {lines}).");
                if (h.StrictCs73)
                {
                    string code = StripCommentsAndStrings(raw);
                    Assert(!code.Contains("float.IsFinite", StringComparison.Ordinal) &&
                           !code.Contains("double.IsFinite", StringComparison.Ordinal),
                        $"{h.Rel} must not use .NET Core-only IsFinite in net472.");
                    Assert(!Regex.IsMatch(code, @"\bis\s+not\b"),
                        $"{h.Rel} must not use C# 9 'is not' in net472.");
                }
            }
        });
    }
}
