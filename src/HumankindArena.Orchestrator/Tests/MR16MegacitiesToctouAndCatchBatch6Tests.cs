using System.Text.RegularExpressions;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-16 Alpha verification suite:
/// 1) merge_city &amp; buy_neighbour_territory optional-then-strict TOCTOU locks against native validators
///    (CanCityBeMergedIntoCity / GetForeignTerritoryBuyoutFailureFlags via SandboxAccess, zero Bug B9 recomputation)
/// 2) Bug B9 pure helper verification (MergeCityQuoteRules.BuyOutpostWithMoneyFlag &amp; ShouldWarnMergeCityB9)
/// 3) ConsulateOrders.cs checks ConsulateFacts.Expansion() != true strictly before ConsulateBinding.Review
/// 4) CombatAndAirPreviews.Nuclear.cs comment aligned with WillDeclareWar &amp; UI modal (zero "NEVER auto-declares war")
/// 5) Bridge MP-EMPTY-CATCH Batch #6 (34 entries / 37 sites -> CaptureDiagnostics.Unavailable()), line caps, LF/CRLF, and net472 C# 7.3 hygiene
/// </summary>
public static class MR16MegacitiesToctouAndCatchBatch6Tests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR16-Alpha assertion failed: " + message);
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

        run("MR16-Alpha-1: merge_city & buy_neighbour_territory enforce optional-then-strict native currency/cost TOCTOU locks inside stillCurrent", () =>
        {
            string root = FindRepoRoot();
            string orders = ReadRepo(root, "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs");
            string sandboxAccess = ReadRepo(root, "src/HumankindLLMBridge/SandboxAccess.cs");

            // Confirm SandboxAccess binds the two native validators verbatim.
            Assert(sandboxAccess.Contains("CanCityBeMergedIntoCity", StringComparison.Ordinal) &&
                   sandboxAccess.Contains("GetForeignTerritoryBuyoutFailureFlags", StringComparison.Ordinal) &&
                   sandboxAccess.Contains("public static bool TryCheckMergeCity(", StringComparison.Ordinal) &&
                   sandboxAccess.Contains("public static bool TryCheckBuyNeighbourTerritory(", StringComparison.Ordinal),
                "SandboxAccess must expose TryCheckMergeCity and TryCheckBuyNeighbourTerritory over native validators.");

            string mergeBody = ExtractSlice(orders, "case \"merge_city\":", "case \"buy_neighbour_territory\":");
            Assert(mergeBody.Contains("hasCurrency != hasCost", StringComparison.Ordinal) &&
                   mergeBody.Contains("EmpireMiscFlags.BuyOutpostWithMoney", StringComparison.Ordinal) &&
                   mergeBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   mergeBody.Contains("AISnapshots.Game?.Turn != currentTurn", StringComparison.Ordinal) &&
                   mergeBody.Contains("SandboxAccess.TryCheckMergeCity(empireIndex, cityToMerge, targetCity, out decimal? nativeCost, out string nativeFlags)", StringComparison.Ordinal) &&
                   mergeBody.Contains("string.Equals(nativeFlags, \"None\", StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal) &&
                   mergeBody.Contains("nativeCost.HasValue && nativeCost.Value == quoted.Value", StringComparison.Ordinal) &&
                   mergeBody.Contains("stillCurrent: Current", StringComparison.Ordinal),
                "merge_city must lock scope, turn, owned Cities, currency (BuyOutpostWithMoney), and native CanCityBeMergedIntoCity cost inside stillCurrent.");

            string mergeCode = StripCommentsAndStrings(mergeBody);
            Assert(!mergeCode.Contains("InfluenceInstantCostMultiplier", StringComparison.Ordinal) &&
                   !mergeCode.Contains("MoneyInstantCostMultiplier", StringComparison.Ordinal),
                "merge_city must never recompute native quotes with instant-cost multipliers (Bug B9).");

            string buyBody = ExtractSlice(orders, "case \"buy_neighbour_territory\":", "case \"liberate_settlement\":");
            Assert(buyBody.Contains("hasCurrency != hasCost", StringComparison.Ordinal) &&
                   buyBody.Contains("string.Equals(expectedCurrency, \"Money\", StringComparison.Ordinal)", StringComparison.Ordinal) &&
                   buyBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   buyBody.Contains("AISnapshots.Game?.Turn != currentTurn", StringComparison.Ordinal) &&
                   buyBody.Contains("SandboxAccess.TryCheckBuyNeighbourTerritory(empireIndex, terrIdx, recvGuid, out decimal? nativeCost, out string nativeFlags)", StringComparison.Ordinal) &&
                   buyBody.Contains("string.Equals(nativeFlags, \"None\", StringComparison.OrdinalIgnoreCase)", StringComparison.Ordinal) &&
                   buyBody.Contains("nativeCost.HasValue && nativeCost.Value == quoted.Value", StringComparison.Ordinal) &&
                   buyBody.Contains("stillCurrent: Current", StringComparison.Ordinal),
                "buy_neighbour_territory must lock scope, turn, owned receiving City, Money currency, and native GetForeignTerritoryBuyoutFailureFlags cost inside stillCurrent.");
            string buyCode = StripCommentsAndStrings(buyBody);
            Assert(!buyCode.Contains("Treasury", StringComparison.OrdinalIgnoreCase) &&
                   !buyCode.Contains("MoneyStock", StringComparison.OrdinalIgnoreCase),
                "buy_neighbour_territory stillCurrent must never read or leak seller treasury delta.");
        });

        run("MR16-Alpha-2: Bug B9 helper MergeCityQuoteRules verifies BuyOutpostWithMoneyFlag and ShouldWarnMergeCityB9 truth table", () =>
        {
            Assert(MergeCityQuoteRules.BuyOutpostWithMoneyFlag == 2097152UL,
                "BuyOutpostWithMoneyFlag must equal raw enum value 2097152UL (1 << 21).");
            Assert(MergeCityQuoteRules.ShouldWarnMergeCityB9(false, 2.0m, 0.5m) == true,
                "Influence currency with Money=2.0 and Influence=0.5 must warn (Bug B9).");
            Assert(MergeCityQuoteRules.ShouldWarnMergeCityB9(true, 2.0m, 0.5m) == false,
                "Money currency must not warn for Bug B9.");
            Assert(MergeCityQuoteRules.ShouldWarnMergeCityB9(false, 1.5m, 1.5m) == false,
                "Equal Money and Influence multipliers must not warn for Bug B9.");
            Assert(MergeCityQuoteRules.ShouldWarnMergeCityB9(false, null, 0.5m) == false,
                "Null Money multiplier must fail closed (false).");
            Assert(MergeCityQuoteRules.ShouldWarnMergeCityB9(false, 2.0m, null) == false,
                "Null Influence multiplier must fail closed (false).");
            Assert(MergeCityQuoteRules.ShouldWarnMergeCityB9(false, null, null) == false,
                "Both null multipliers must fail closed (false).");
            Assert(MergeCityQuoteRules.ShouldWarnMergeCityB9(true, null, null) == false,
                "Money currency with null multipliers must fail closed (false).");
        });

        run("MR16-Alpha-3: ConsulateOrders checks ConsulateFacts.Expansion() != true strictly before ConsulateBinding.Review", () =>
        {
            string root = FindRepoRoot();
            string consulate = ReadRepo(root, "src/HumankindLLMBridge/Orders/ConsulateOrders.cs");
            string entry = ExtractSlice(consulate, "SendConsulateChoice(", "bool Live()");

            int guardIdx = entry.IndexOf("if (ConsulateFacts.Expansion() != true)", StringComparison.Ordinal);
            int msgIdx = entry.IndexOf("DiplomacyExpansionInactive", StringComparison.Ordinal);
            int snapshotIdx = entry.IndexOf("SnapshotSyncHook.GetEmpireHumanView(", StringComparison.Ordinal);
            int reviewIdx = entry.IndexOf("ConsulateBinding.Review(", StringComparison.Ordinal);

            Assert(guardIdx > 0 && msgIdx > guardIdx,
                "ConsulateOrders.SendConsulateChoice must fail closed with DiplomacyExpansionInactive when ConsulateFacts.Expansion() != true.");
            Assert(guardIdx < snapshotIdx && guardIdx < reviewIdx,
                "ConsulateOrders DLC6 guard must run strictly before GetEmpireHumanView and ConsulateBinding.Review.");

            string liveBody = ExtractSlice(consulate, "bool Live()", "Order order;");
            Assert(liveBody.Contains("ConsulateFacts.Expansion()!=true", StringComparison.Ordinal),
                "ConsulateOrders.Live() must retain the in-sync-thread DLC6 re-check.");
        });

        run("MR16-Alpha-4: CombatAndAirPreviews.Nuclear comment matches WillDeclareWar and UI modal contract", () =>
        {
            string root = FindRepoRoot();
            string nuclear = ReadRepo(root, "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs");

            Assert(!nuclear.Contains("NEVER auto-declares war", StringComparison.OrdinalIgnoreCase),
                "Contradictory 'NEVER auto-declares war' comment must be removed from CombatAndAirPreviews.Nuclear.cs.");
            Assert(nuclear.Contains("SquadronNuclearStrikeCursor.MessageModalWindow_AcceptDeclareWarAndPostOrder", StringComparison.Ordinal),
                "Nuclear comment must cite SquadronNuclearStrikeCursor.MessageModalWindow_AcceptDeclareWarAndPostOrder.");
            Assert(nuclear.Contains("CombatPreviewChecks.EvaluateNuclearAutoWar(after, targetTile.Value, targetFailureFlags)", StringComparison.Ordinal) &&
                   nuclear.Contains("finalTargetFlags.Value == SquadronActionFailureFlags.DiplomaticAbilityCannotNuclearStrike", StringComparison.Ordinal) &&
                   nuclear.Contains("WillDeclareWar = willDeclareWar", StringComparison.Ordinal),
                "WillDeclareWar evaluation logic must remain unchanged.");
        });

        run("MR16-Alpha-5: Batch #6 (34 entries / 37 sites) clears all silent catches, obeys line caps, preserves LF/CRLF, and stays C# 7.3 / net472 clean", () =>
        {
            string root = FindRepoRoot();
            var batch6 = new (string Rel, int MinCalls, int MaxLines, bool ExpectCrlf)[]
            {
                ("src/HumankindLLMBridge/RenderModeController.cs", 9, 960, false),
                ("src/HumankindLLMBridge/EffectMapperAccess.cs", 7, 960, false),
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 6, 975, false),
                ("src/HumankindLLMBridge/CivicChoiceNativeEffects.cs", 5, 960, false),
                ("src/HumankindLLMBridge/LocalizationResolver.cs", 5, 960, false),
                ("src/HumankindLLMBridge/Orders/OwnLicenseObserver.cs", 5, 960, false)
            };
            foreach (var item in batch6)
            {
                string raw = item.Rel == "src/HumankindLLMBridge/BridgeHttpServer.cs"
                    ? ReadRepo(root, item.Rel) + "\n" + ReadRepo(root, "src/HumankindLLMBridge/BridgeHttpServer.Transport.cs")
                    : ReadRepo(root, item.Rel);
                int cdCount = Regex.Matches(raw, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count;
                Assert(cdCount >= item.MinCalls, $"{item.Rel} expected >= {item.MinCalls} CaptureDiagnostics.Unavailable() calls, got {cdCount}.");
                Assert(!HasSilentCatch(raw), $"{item.Rel} still contains a silent/empty catch block.");
            }

            var hygiene = new (string Rel, int MaxLines, bool ExpectCrlf, bool StrictCs73)[]
            {
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 960, true, true),
                ("src/PlayerScope/PlayerRules/MergeCityQuoteRules.cs", 100, false, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs", 960, false, true),
                ("src/HumankindLLMBridge/Orders/ConsulateOrders.cs", 960, false, true),
                ("src/HumankindLLMBridge/RenderModeController.cs", 960, false, true),
                ("src/HumankindLLMBridge/EffectMapperAccess.cs", 960, false, true),
                ("src/HumankindLLMBridge/BridgeHttpServer.cs", 975, false, true),
                ("src/HumankindLLMBridge/BridgeHttpServer.Transport.cs", 300, false, true),
                ("src/HumankindLLMBridge/CivicChoiceNativeEffects.cs", 960, false, true),
                ("src/HumankindLLMBridge/LocalizationResolver.cs", 960, false, true),
                ("src/HumankindLLMBridge/Orders/OwnLicenseObserver.cs", 960, false, true),
                ("src/HumankindArena.Orchestrator/Tests/MR16MegacitiesToctouAndCatchBatch6Tests.cs", 1000, false, false)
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
