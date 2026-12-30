using System.Text.RegularExpressions;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-20 Alpha verification suite:
/// 1) MR19 P1-3: SnapshotSyncHook raises SyncCaptureWaitMs (450 -> 3000) for heavy late-turn captures
///    and extends TryWaitSingleSeatOnSyncThread budget to PublicationWaitMs while _capturesInProgress > 0,
///    preserving all _inOffSyncFallbackCapture, FallbackMutexTimeoutMs (1500), FallbackMutexMaxAttempts (4),
///    and PublicationWaitMs (14000) safety guards.
/// 2) Bug B1: LateWarTelemetryExtractor.Diplomacy.cs (actual location of ResolveLogParameterName) guards
///    DiplomaticLogEntryType.ResourceTrade with param == 65 returning
///    "unknown/category (engine bug B1 hardcoded 65)" before ResourceType enum lookup (<= 800L, LF).
/// 3) DiplomaticAction 0..54 parity: DiplomacyAndCongressOrders.cs blocks FirstMeet(35), ForceWhitePeace(36),
///    DeclareForcedWar(39), ForceSign*(40..46), Count(55), and routes ProposeConsulatAgreement(49) exclusively
///    to the consulate channel; BilateralOrderRules mirrors Internal, IsDedicatedChannel, and
///    IsGenericEmbassyAction without breaking existing callers.
/// 4) Bridge MP-EMPTY-CATCH Batch #10 (20 files, 20 entries / 20 sites -> mustPurge: 47 -> 27):
///    0 silent catches, CaptureDiagnostics.Unavailable() present, strict line caps
///    (MapAndSettlementExtractor.cs <= 959L, DiplomacyAndMinorExtractor.cs <= 960L, all <= 1,000L),
///    and exact CRLF/LF preservation.
/// 5) net472 C# 7.3 hygiene & balanced delimiters across all Batch #10 and Task 1/2 files.
/// </summary>
public static class MR20DiplomacySyncFixAndCatchBatch10Tests
{
    private static readonly string[] Batch10Files =
    {
        "src/HumankindLLMBridge/CivicChoiceNativeEffects.Extra.cs",
        "src/HumankindLLMBridge/DefinitionInspector.Aliases.cs",
        "src/HumankindLLMBridge/DefinitionInspector.UnitContext.cs",
        "src/HumankindLLMBridge/Extractors/AgreementProgress.cs",
        "src/HumankindLLMBridge/Extractors/AnnexPosition.cs",
        "src/HumankindLLMBridge/Extractors/CultureReadings.cs",
        "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs",
        "src/HumankindLLMBridge/Extractors/LiveSurrender.cs",
        "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs",
        "src/HumankindLLMBridge/Extractors/MapPingFacts.cs",
        "src/HumankindLLMBridge/Extractors/MarketCategoryVisibility.cs",
        "src/HumankindLLMBridge/Extractors/MetaEraEconomyExtractor.cs",
        "src/HumankindLLMBridge/Extractors/MilitaryL1Pools.cs",
        "src/HumankindLLMBridge/Extractors/NativeEntityNames.cs",
        "src/HumankindLLMBridge/Extractors/OwnBeliefStrengths.cs",
        "src/HumankindLLMBridge/Extractors/OwnFormationQuote.cs",
        "src/HumankindLLMBridge/Extractors/OwnStrikeReports.cs",
        "src/HumankindLLMBridge/Extractors/SeatArmySight.cs",
        "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs",
        "src/HumankindLLMBridge/Extractors/VisibleRoadSegments.cs"
    };

    private static readonly HashSet<string> Batch10CrlfFiles = new(StringComparer.Ordinal)
    {
        "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs",
        "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs",
        "src/HumankindLLMBridge/Extractors/StateExtractorCore.cs"
    };

    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR20-Alpha assertion failed: " + message);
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

        run("MR20-Alpha-1: SnapshotSyncHook raises SyncCaptureWaitMs for heavy late turns while keeping sync safety guards", () =>
        {
            string root = FindRepoRoot();
            string sync = ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.cs");
            string single = ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs");
            string late = ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs");

            var waitMatch = Regex.Match(sync, @"private\s+const\s+int\s+SyncCaptureWaitMs\s*=\s*(\d+)\s*;");
            var fbTimeoutMatch = Regex.Match(sync, @"private\s+const\s+int\s+FallbackMutexTimeoutMs\s*=\s*(\d+)\s*;");
            var fbAttemptsMatch = Regex.Match(sync, @"private\s+const\s+int\s+FallbackMutexMaxAttempts\s*=\s*(\d+)\s*;");
            var pubWaitMatch = Regex.Match(sync, @"internal\s+const\s+int\s+PublicationWaitMs\s*=\s*(\d+)\s*;");
            Assert(waitMatch.Success && fbTimeoutMatch.Success && fbAttemptsMatch.Success && pubWaitMatch.Success,
                "SnapshotSyncHook wait constants must be declared.");

            int syncWaitMs = int.Parse(waitMatch.Groups[1].Value);
            int fbTimeoutMs = int.Parse(fbTimeoutMatch.Groups[1].Value);
            int fbAttempts = int.Parse(fbAttemptsMatch.Groups[1].Value);
            int pubWaitMs = int.Parse(pubWaitMatch.Groups[1].Value);

            Assert(syncWaitMs >= 2000 && syncWaitMs <= 5000,
                $"SyncCaptureWaitMs ({syncWaitMs}) must give heavy T420 domains enough sync budget while remaining bounded.");
            Assert(fbTimeoutMs == 1500 && fbAttempts == 4 && pubWaitMs == 14000,
                "FallbackMutexTimeoutMs (1500), FallbackMutexMaxAttempts (4), and PublicationWaitMs (14000) must remain intact.");
            Assert(syncWaitMs + fbTimeoutMs * fbAttempts <= pubWaitMs,
                $"SyncCaptureWaitMs ({syncWaitMs}) + fallback window ({fbTimeoutMs * fbAttempts}) must fit inside PublicationWaitMs ({pubWaitMs}).");

            string waitSingleBody = ExtractSlice(single, "private static bool TryWaitSingleSeatOnSyncThread(", "private static void ProcessPendingSingleSeatOnSyncThread(");
            Assert(waitSingleBody.Contains("int budget = _capturesInProgress > 0 ? PublicationWaitMs : SyncCaptureWaitMs;", StringComparison.Ordinal) &&
                   waitSingleBody.Contains("int remaining = budget - (int)wait.ElapsedMilliseconds;", StringComparison.Ordinal),
                "TryWaitSingleSeatOnSyncThread must wait up to PublicationWaitMs while _capturesInProgress > 0.");

            Assert(sync.Contains("_inOffSyncFallbackCapture = !IsOnSandboxSyncThread;", StringComparison.Ordinal) &&
                   single.Contains("_inOffSyncFallbackCapture = !IsOnSandboxSyncThread;", StringComparison.Ordinal) &&
                   late.Contains("_inOffSyncFallbackCapture = true;", StringComparison.Ordinal) &&
                   late.Contains("if (_shutdown || !SandboxManager.IsStarted || _inOffSyncFallbackCapture)", StringComparison.Ordinal) &&
                   late.Contains("WarnSyncDispatchThrottled(", StringComparison.Ordinal),
                "All _inOffSyncFallbackCapture guards and throttled warnings must remain intact.");
        });

        run("MR20-Alpha-2: LateWarTelemetryExtractor.Diplomacy guards DiplomaticParameter == 65 (B1) before ResourceType lookup", () =>
        {
            string root = FindRepoRoot();
            string rel = "src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs";
            string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            byte[] bytes = File.ReadAllBytes(full);
            Assert(!bytes.Contains((byte)'\r'), $"{rel} must preserve LF line endings.");
            int lineCount = File.ReadAllLines(full).Length;
            Assert(lineCount <= 800, $"{rel} exceeds 800L cap ({lineCount}L).");

            string src = ReadRepo(root, rel);
            string body = ExtractSlice(src, "private static string ResolveLogParameterName(", "private static List<ResourceAccessDetailDto> MapResourceAccessArray(");
            int caseIdx = body.IndexOf("case DiplomaticLogEntryType.ResourceTrade:", StringComparison.Ordinal);
            int b1GuardIdx = body.IndexOf("if (param == 65) return \"unknown/category (engine bug B1 hardcoded 65)\";", StringComparison.Ordinal);
            int enumIdx = body.IndexOf("Enum.IsDefined(typeof(ResourceType), param)", StringComparison.Ordinal);
            Assert(caseIdx >= 0 && b1GuardIdx > caseIdx && enumIdx > b1GuardIdx,
                "ResourceTrade must return the B1 hardcoded-65 sentinel BEFORE calling Enum.IsDefined(typeof(ResourceType), param).");
            Assert(!body.Contains("ResourceCategory", StringComparison.Ordinal),
                "ResolveLogParameterName must never map DiplomaticParameter onto ResourceCategory.");
        });

        run("MR20-Alpha-3: DiplomacyAndCongressOrders and BilateralOrderRules keep DiplomaticAction 0..54 parity", () =>
        {
            string root = FindRepoRoot();
            string orders = ReadRepo(root, "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs");

            string dispatchBody = ExtractSlice(orders, "case \"diplomatic_action\":", "case \"grievance_action_batch\":");
            Assert(dispatchBody.Contains("if (dipAction==DiplomaticAction.ProposeConsulatAgreement)", StringComparison.Ordinal) &&
                   dispatchBody.Contains("if (!IsAllowedHumanDiplomaticAction(dipAction))", StringComparison.Ordinal) &&
                   dispatchBody.Contains("IsDedicatedChannelDiplomaticAction(dipAction)", StringComparison.Ordinal),
                "diplomatic_action must reject ProposeConsulatAgreement(49), forbidden internal actions, and dedicated-channel actions.");

            string allowedBody = ExtractSlice(orders, "private static bool IsAllowedHumanDiplomaticAction(", "private static GameActionResultDto ExecuteConfigureGift(");
            string[] blocked =
            {
                "FirstMeet", "ForceWhitePeace", "DeclareForcedWar",
                "ForceSignAlliance", "ForceSignEndWar", "ForceSignEndCrisis",
                "ForceSignCulturalAgreement", "ForceSignInformationAgreement",
                "ForceSignEconomicalAgreement", "ForceSignMilitaryAgreement",
                "Count"
            };
            foreach (string name in blocked)
            {
                Assert(allowedBody.Contains($"case DiplomaticAction.{name}:", StringComparison.Ordinal),
                    $"IsAllowedHumanDiplomaticAction must block DiplomaticAction.{name}.");
                Assert(BilateralOrderRules.Internal(name),
                    $"BilateralOrderRules.Internal('{name}') must return true.");
                Assert(!BilateralOrderRules.IsGenericEmbassyAction(name),
                    $"BilateralOrderRules.IsGenericEmbassyAction('{name}') must return false.");
            }

            string dedicatedBody = ExtractSlice(orders, "private static bool IsDedicatedChannelDiplomaticAction(", "private static bool IsAllowedHumanDiplomaticAction(");
            string[] dedicated =
            {
                "DeclareSurrender", "StartToFillSurrenderProposition", "CancelSurrenderProposition",
                "ProposeToSurrender", "RefuseSurrender", "AcceptSurrender",
                "AllowToForceOtherToSurrender", "AllowToForceOtherToSurrenderToAlly",
                "StartToFillGiftProposition", "CancelGiftProposition",
                "ProposeGift", "AcceptGift", "RefuseGift"
            };
            foreach (string name in dedicated)
            {
                Assert(dedicatedBody.Contains($"case DiplomaticAction.{name}:", StringComparison.Ordinal),
                    $"IsDedicatedChannelDiplomaticAction must include DiplomaticAction.{name}.");
                Assert(BilateralOrderRules.IsDedicatedChannel(name),
                    $"BilateralOrderRules.IsDedicatedChannel('{name}') must return true.");
                Assert(!BilateralOrderRules.IsGenericEmbassyAction(name),
                    $"BilateralOrderRules.IsGenericEmbassyAction('{name}') must return false.");
            }

            Assert(!BilateralOrderRules.Internal("AllowToForceOtherToSurrender") &&
                   !BilateralOrderRules.Internal("AllowToForceOtherToSurrenderToAlly") &&
                   BilateralOrderRules.IsDedicatedChannel("ProposeConsulatAgreement") &&
                   !BilateralOrderRules.IsGenericEmbassyAction("ProposeConsulatAgreement") &&
                   BilateralOrderRules.IsGenericEmbassyAction("DeclareFormalWar") &&
                   BilateralOrderRules.IsGenericEmbassyAction("ProposeEndWarTreaty"),
                "BilateralOrderRules must preserve legitimate human force-surrender actions, route ProposeConsulatAgreement(49) to dedicated channel, and allow generic embassy actions.");
        });

        run("MR20-Alpha-4: Batch #10 (20 files) has 0 silent catches, CaptureDiagnostics.Unavailable(), line caps, and exact CRLF/LF", () =>
        {
            string root = FindRepoRoot();
            Assert(Batch10Files.Length == 20, "Batch #10 must cover exactly 20 files.");

            foreach (string rel in Batch10Files)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] bytes = File.ReadAllBytes(full);
                bool expectCrlf = Batch10CrlfFiles.Contains(rel);
                if (expectCrlf)
                {
                    int cr = bytes.Count(b => b == (byte)'\r');
                    int lf = bytes.Count(b => b == (byte)'\n');
                    Assert(cr > 0 && cr == lf, $"Expected pure CRLF line endings preserved in {rel} (CR={cr}, LF={lf}).");
                }
                else
                {
                    Assert(!bytes.Contains((byte)'\r'), $"Unexpected CRLF/CR in LF file: {rel}");
                }

                int lineCount = File.ReadAllLines(full).Length;
                int cap = rel.EndsWith("MapAndSettlementExtractor.cs", StringComparison.Ordinal) ? 959
                    : rel.EndsWith("DiplomacyAndMinorExtractor.cs", StringComparison.Ordinal) ? 960
                    : 1000;
                Assert(lineCount <= cap, $"{rel} exceeds line cap {cap} ({lineCount}L).");

                string text = System.Text.Encoding.UTF8.GetString(bytes);
                Assert(!HasSilentCatch(text), $"Silent catch remains in Batch #10 file: {rel}");
                Assert(text.Contains("CaptureDiagnostics.Unavailable();", StringComparison.Ordinal),
                    $"Batch #10 file must call CaptureDiagnostics.Unavailable(): {rel}");
            }
        });

        run("MR20-Alpha-5: net472 C# 7.3 hygiene and balanced delimiters across Batch #10 and Task 1/2 files", () =>
        {
            string root = FindRepoRoot();
            string[] extraFiles =
            {
                "src/HumankindLLMBridge/SnapshotSyncHook.cs",
                "src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs",
                "src/HumankindLLMBridge/Extractors/LateWarTelemetryExtractor.Diplomacy.cs",
                "src/HumankindLLMBridge/Orders/DiplomacyAndCongressOrders.cs",
                "src/PlayerScope/PlayerRules/BilateralOrderRules.cs"
            };

            foreach (string rel in Batch10Files.Concat(extraFiles))
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                string text = File.ReadAllText(full);
                string code = StripCommentsAndStrings(text);
                int braceBalance = code.Count(c => c == '{') - code.Count(c => c == '}');
                int parenBalance = code.Count(c => c == '(') - code.Count(c => c == ')');
                Assert(braceBalance == 0 && parenBalance == 0,
                    $"Unbalanced delimiters in {rel}: brace={braceBalance}, paren={parenBalance}.");
                Assert(!Regex.IsMatch(code, @"\b(?:float|double)\.IsFinite\b"),
                    $"Forbidden IsFinite call in net472 file: {rel}");
                Assert(!Regex.IsMatch(code, @"\bis\s+not\b"),
                    $"Forbidden C# 9 'is not' pattern in net472 file: {rel}");
                int lineCount = File.ReadAllLines(full).Length;
                Assert(lineCount <= 1000, $"{rel} exceeds 1,000 lines ({lineCount}L).");
            }
        });
    }
}
