using System.Text.Json;
using System.Text.RegularExpressions;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-15 Alpha verification suite:
/// 1) Bridge DLC6=false fail-closed guards in CongressOrders.cs &amp; MilitaryAndCombatOrders.cs (7 DLC6 ops; steal_trade untouched) + Stealth redaction check
/// 2) CombatAndAirPreviews.Nuclear.cs pure ResolveNuclearTargetStatus helper precedence, GUID redaction, and EvaluateNuclearAutoWar invariants
/// 3) MatchRulesSnapshotDto.DiplomacyExpansionActive default null + JSON round-trip + MatchRulesExtractor population
/// 4) MP-RET-NEG1 cleared (2 -> 0): ReadLastAiSyncFrame &amp; ReadLiveSandboxFrame return int? (null, never -1)
/// 5) Bridge MP-EMPTY-CATCH Batch #5 (35 entries / 44 sites -> CaptureDiagnostics.Unavailable()), line caps, LF/CRLF, and net472 C# 7.3 hygiene
/// </summary>
public static class MR15BridgeDlc6NuclearAndPurityTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException("MR15-Alpha assertion failed: " + message);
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

        run("MR15-Alpha-1: CongressOrders and 7 DLC6 agent ops fail closed when ConsulateFacts.Expansion() != true (steal_trade untouched; Stealth redaction intact)", () =>
        {
            string root = FindRepoRoot();
            string congress = ReadRepo(root, "src/HumankindLLMBridge/Orders/CongressOrders.cs");
            string dispatchBody = ExtractSlice(congress, "DispatchCongress(", "bool Current()=>");
            Assert(dispatchBody.Contains("if (ConsulateFacts.Expansion() != true)", StringComparison.Ordinal) &&
                   dispatchBody.Contains("DiplomacyExpansionInactive: Congress requires DiplomacyExpansionPack (DLC6).", StringComparison.Ordinal),
                "CongressOrders.DispatchCongress must fail closed at entry when DiplomacyExpansionPack (DLC6) is inactive or unknown.");

            string currentBody = ExtractSlice(congress, "bool Current()=>", "if (key==\"start_civic_vote\")");
            Assert(currentBody.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   currentBody.Contains("if (ConsulateFacts.Expansion() != true)return false;", StringComparison.Ordinal),
                "CongressOrders.Current() must re-verify ConsulateFacts.Expansion() == true on the Sandbox sync thread.");

            string military = ReadRepo(root, "src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs");
            string[] dlc6Ops =
            {
                "watch_city",
                "manipulate_city",
                "disrupt_district",
                "exploit_district",
                "track_army",
                "disorganize_army",
                "create_army_decoy"
            };
            foreach (string op in dlc6Ops)
            {
                string caseBody = ExtractSlice(military, $"case \"{op}\":", "return SendFieldOrder(");
                Assert(caseBody.Contains("if (ConsulateFacts.Expansion() != true)", StringComparison.Ordinal) &&
                       caseBody.Contains($"DiplomacyExpansionInactive: {op} requires DiplomacyExpansionPack (DLC6).", StringComparison.Ordinal),
                    $"MilitaryAndCombatOrders case '{op}' must fail closed on ConsulateFacts.Expansion() != true before SendFieldOrder.");
            }

            string stealTradeBody = ExtractSlice(military, "case \"steal_trade\":", "case \"track_army\":");
            Assert(!stealTradeBody.Contains("ConsulateFacts.Expansion()", StringComparison.Ordinal) &&
                   !stealTradeBody.Contains("DiplomacyExpansionInactive", StringComparison.Ordinal),
                "steal_trade has 0 IsValid(6) refs and must NOT be blocked by the DLC6 guard.");

            string stealth = ReadRepo(root, "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Stealth.cs");
            Assert(stealth.Contains("request.DetectionPerMajorEmpireIndex", StringComparison.Ordinal) &&
                   stealth.Contains("i==viewer || others[i]==FixedPoint.Zero", StringComparison.Ordinal) &&
                   stealth.Contains("!CombatPreviewChecks.KnowsEmpire(before,i) || !CombatPreviewChecks.KnowsEmpire(after,i)", StringComparison.Ordinal) &&
                   stealth.Contains("result.HostileDetectionKnownEmpireIndex=i;", StringComparison.Ordinal),
                "CombatAndAirPreviews.Stealth.cs must retain full DetectionPerMajorEmpireIndex redaction for self, zero, and unmet empires.");
        });

        run("MR15-Alpha-2: ResolveNuclearTargetStatus precedence preserves TargetOutOfRange, 2-arg fallback, GUID redaction, and EvaluateNuclearAutoWar truth table", () =>
        {
            string root = FindRepoRoot();
            string nuclear = ReadRepo(root, "src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs");

            int helperIdx = nuclear.IndexOf("internal static string ResolveNuclearTargetStatus(", StringComparison.Ordinal);
            int invokeIdx = nuclear.IndexOf("MiGetNuclearFailureFlags.Invoke", StringComparison.Ordinal);
            Assert(helperIdx > 0 && invokeIdx > helperIdx,
                "ResolveNuclearTargetStatus must be declared as internal static helper before MiGetNuclearFailureFlags.Invoke.");

            string helperBody = ExtractSlice(nuclear, "internal static string ResolveNuclearTargetStatus(", "private static bool TryEvaluateNuclearDistrictFlags(object simSq, int tile");
            int rangeIdx = helperBody.IndexOf("if (distance > maxRange)", StringComparison.Ordinal);
            int targetIdx = helperBody.IndexOf("if (targetExists == true)", StringComparison.Ordinal);
            int noTargetIdx = helperBody.IndexOf("if (targetExists == false)", StringComparison.Ordinal);
            Assert(rangeIdx > 0 && targetIdx > rangeIdx && noTargetIdx > targetIdx,
                "ResolveNuclearTargetStatus must check distance > maxRange before targetExists branches.");
            Assert(helperBody.Contains("SquadronActionFailureFlags.TargetOutOfRange", StringComparison.Ordinal) &&
                   helperBody.Contains("SquadronActionFailureFlags.SquadronLockedByBattle", StringComparison.Ordinal) &&
                   helperBody.Contains("SquadronActionFailureFlags.CannotNuclearStrikeSameTarget", StringComparison.Ordinal) &&
                   helperBody.Contains("if (!usedTwoArgFallback || !twoArgSucceeded)", StringComparison.Ordinal) &&
                   helperBody.Contains("failureStatus = \"Unavailable\";", StringComparison.Ordinal) &&
                   helperBody.Contains("return \"NoTargetOnTile\";", StringComparison.Ordinal),
                "ResolveNuclearTargetStatus missing required fail-closed precedence guard.");

            int callIdx = nuclear.IndexOf("ResolveNuclearTargetStatus(", invokeIdx, StringComparison.Ordinal);
            Assert(callIdx > invokeIdx, "InspectNuclearReadinessPreview must call ResolveNuclearTargetStatus on live target results.");
            Assert(nuclear.Contains("TryEvaluateNuclearDistrictFlags(simSq, targetGuid, out parsedTargetFlags)", StringComparison.Ordinal) &&
                   nuclear.Contains("TryEvaluateNuclearDistrictFlags(simSq, tile, out parsedTargetFlags)", StringComparison.Ordinal),
                "2-arg district fallback must prefer targetArgs[2] GUID with DistrictMap[tile] fallback.");
            int dtoIdx = nuclear.IndexOf("new NuclearReadinessPreviewDto", StringComparison.Ordinal);
            Assert(dtoIdx > 0 && !nuclear.Substring(dtoIdx).Contains("targetGuid", StringComparison.Ordinal),
                "Foreign targetGuid must never be exported onto NuclearReadinessPreviewDto.");
            Assert(nuclear.Contains("CombatPreviewChecks.EvaluateNuclearAutoWar(after, targetTile.Value, targetFailureFlags)", StringComparison.Ordinal) &&
                   nuclear.Contains("finalTargetFlags.Value == SquadronActionFailureFlags.DiplomaticAbilityCannotNuclearStrike", StringComparison.Ordinal),
                "WillDeclareWar must remain strictly tied to EvaluateNuclearAutoWar and DiplomaticAbilityCannotNuclearStrike.");

            // Offline EvaluateNuclearAutoWar + SafeResponse truth table verification
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    EmpireIndex = 0, Turn = 100, SandboxFrame = 500, NumberOfMajorEmpires = 3,
                    WorldWidth = 8, WorldHeight = 8,
                    GameId = "mr15-g", LoadId = "mr15-l",
                    KnownFameStandings = new List<FameStandingDto>
                    {
                        new FameStandingDto { EmpireIndex = 0, IsSelf = true },
                        new FameStandingDto { EmpireIndex = 1, IsSelf = false }
                    }
                },
                Map = new MapVisionState
                {
                    HexTilesIncluded = true,
                    ExploredTerritories = new List<TerritoryCompleteState>
                    {
                        new TerritoryCompleteState { TerritoryIndex = 1, OwnerEmpireIndex = 1, Claimed = true },
                        new TerritoryCompleteState { TerritoryIndex = 2, OwnerEmpireIndex = 2, Claimed = true }
                    },
                    ExploredHexTiles = new List<HexTileCompleteState>
                    {
                        new HexTileCompleteState { TileIndex = 10, Column = 2, Row = 1, TerritoryIndex = 1, VisibilityState = "LiveVisible" },
                        new HexTileCompleteState { TileIndex = 20, Column = 4, Row = 2, TerritoryIndex = 2, VisibilityState = "LiveVisible" }
                    }
                },
                Military = new MilitaryCompleteState
                {
                    OwnSquadrons = new List<SquadronCompleteState>
                    {
                        new SquadronCompleteState
                        {
                            SquadronGuid = 9001UL, OwnerEmpireIndex = 0, TileIndex = 10,
                            Units = new List<UnitCompleteState> { new UnitCompleteState { UnitGuid = 90011UL } }
                        }
                    }
                }
            };
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 10, "DiplomaticAbilityCannotAttackAlly") == false,
                "Ally flag must produce WillDeclareWar=false.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 10, "TargetOutOfRange") == false,
                "TargetOutOfRange must never produce WillDeclareWar=true.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 10, "None") == false,
                "None flag must produce WillDeclareWar=false.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 10, "DiplomaticAbilityCannotNuclearStrike") == true,
                "Known major DiplomaticAbilityCannotNuclearStrike must match EvaluateNuclearAutoWar=true.");
            Assert(CombatPreviewChecks.EvaluateNuclearAutoWar(view, 20, "DiplomaticAbilityCannotNuclearStrike") == null,
                "Unmet major territory must withhold WillDeclareWar (null).");

            var rangeReq = new NativeCombatQueryRequest
            {
                Kind = CombatPreviewChecks.NuclearReadinessKind, Viewer = 0, Turn = 100,
                GameId = "mr15-g", LoadId = "mr15-l", SquadronGuid = 9001UL, TileIndex = 10
            };
            var rangeResp = new NativeCombatQueryResponse
            {
                Selection = rangeReq, Succeeded = true, SandboxFrame = 500, RequestStatus = "Ok",
                NuclearReadiness = new NuclearReadinessPreviewDto
                {
                    SquadronGuid = 9001UL,
                    Units = new List<NuclearReadinessUnitDto> { new NuclearReadinessUnitDto { UnitGuid = 90011UL, FailureFlags = "None", CanLaunch = true } },
                    TargetTileIndex = 10, TargetColumn = 2, TargetRow = 1, TargetExists = null, TargetFailureFlags = "TargetOutOfRange",
                    CanStrikeTarget = false, WillDeclareWar = null
                }
            };
            Assert(CombatPreviewChecks.SafeResponse(view, view, rangeReq, rangeResp),
                "SafeResponse must accept TargetOutOfRange with TargetExists=null, CanStrikeTarget=false, WillDeclareWar=null.");
            rangeResp.NuclearReadiness.WillDeclareWar = true;
            Assert(!CombatPreviewChecks.SafeResponse(view, view, rangeReq, rangeResp),
                "SafeResponse must reject WillDeclareWar=true on TargetOutOfRange.");
        });

        run("MR15-Alpha-3: MatchRulesSnapshotDto.DiplomacyExpansionActive defaults to null and MatchRulesExtractor populates it from ConsulateFacts.Expansion()", () =>
        {
            var empty = new MatchRulesSnapshotDto();
            Assert(empty.DiplomacyExpansionActive == null, "DiplomacyExpansionActive must default to null (unknown).");

            string nullJson = JsonSerializer.Serialize(empty);
            Assert(JsonSerializer.Deserialize<MatchRulesSnapshotDto>(nullJson)?.DiplomacyExpansionActive == null,
                "Null DiplomacyExpansionActive must round-trip as null.");

            empty.DiplomacyExpansionActive = false;
            Assert(JsonSerializer.Deserialize<MatchRulesSnapshotDto>(JsonSerializer.Serialize(empty))?.DiplomacyExpansionActive == false,
                "False DiplomacyExpansionActive must round-trip as false.");

            empty.DiplomacyExpansionActive = true;
            Assert(JsonSerializer.Deserialize<MatchRulesSnapshotDto>(JsonSerializer.Serialize(empty))?.DiplomacyExpansionActive == true,
                "True DiplomacyExpansionActive must round-trip as true.");

            string root = FindRepoRoot();
            string extractor = ReadRepo(root, "src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs");
            string extractBody = ExtractSlice(extractor, "private static MatchRulesSnapshotDto ExtractOnMainThread(", "private static int? ReadSandboxFrame()");
            string refreshBody = ExtractSlice(extractor, "private static MatchRulesSnapshotDto RefreshDynamicFieldsOnMainThread(", "private static MatchRulesSnapshotDto CloneWithDynamicFields(");
            string cloneBody = ExtractSlice(extractor, "private static MatchRulesSnapshotDto CloneWithDynamicFields(", "private static int? ReadLiveGlobalEraIndex()");

            Assert(extractBody.Contains("DiplomacyExpansionActive = ConsulateFacts.Expansion()", StringComparison.Ordinal),
                "MatchRulesExtractor.ExtractOnMainThread must populate DiplomacyExpansionActive from ConsulateFacts.Expansion().");
            Assert(refreshBody.Contains("ConsulateFacts.Expansion()", StringComparison.Ordinal) &&
                   cloneBody.Contains("DiplomacyExpansionActive = diplomacyExpansionActive", StringComparison.Ordinal),
                "MatchRulesExtractor cached refresh path must keep DiplomacyExpansionActive populated from ConsulateFacts.Expansion().");
        });

        run("MR15-Alpha-4: MP-RET-NEG1 cleared (2 -> 0) via nullable int? ReadLastAiSyncFrame and ReadLiveSandboxFrame", () =>
        {
            string root = FindRepoRoot();
            string lateUpdate = ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs");
            string syncHook = ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.cs");
            string singleSeat = ReadRepo(root, "src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs");
            string costCache = ReadRepo(root, "src/HumankindLLMBridge/Extractors/SandboxCostCache.cs");

            string lastSyncBody = ExtractSlice(lateUpdate, "private static int? ReadLastAiSyncFrame()", "private static void CancelSyncWorkItem(");
            Assert(!lastSyncBody.Contains("return -1;", StringComparison.Ordinal) &&
                   lastSyncBody.Contains("return null;", StringComparison.Ordinal),
                "ReadLastAiSyncFrame must return int? null instead of -1 sentinel.");

            string gateBody = ExtractSlice(lateUpdate, "internal static bool AreSnapshotsSyncedForLiveFrame(", "private static void TryCompleteFullAiSync(");
            Assert(gateBody.Contains("int? liveFrame, int? lastSyncFrame", StringComparison.Ordinal) &&
                   gateBody.Contains("!liveFrame.HasValue", StringComparison.Ordinal) &&
                   gateBody.Contains("!lastSyncFrame.HasValue", StringComparison.Ordinal),
                "AreSnapshotsSyncedForLiveFrame must accept nullable int? liveFrame and lastSyncFrame.");

            string liveFrameBody = ExtractSlice(syncHook, "internal static int? ReadLiveSandboxFrameInternal()", "private static bool WaitForOneBattleSync(");
            Assert(liveFrameBody.Contains("private static int? ReadLiveSandboxFrame()", StringComparison.Ordinal) &&
                   !liveFrameBody.Contains("return -1;", StringComparison.Ordinal) &&
                   liveFrameBody.Contains("return null;", StringComparison.Ordinal),
                "ReadLiveSandboxFrameInternal/ReadLiveSandboxFrame must return int? null instead of -1 sentinel.");
            Assert(syncHook.Contains("private static bool WaitForOneBattleSync(MatchSnapshotLifetime scope, int? currentSandboxFrame)", StringComparison.Ordinal) &&
                   singleSeat.Contains("int? currentSandboxFrame = ReadLiveSandboxFrame();", StringComparison.Ordinal) &&
                   costCache.Contains("int? liveFrame = SnapshotSyncHook.ReadLiveSandboxFrameInternal();", StringComparison.Ordinal) &&
                   costCache.Contains("liveFrame.HasValue && liveFrame.Value >= 0", StringComparison.Ordinal),
                "All callers of ReadLiveSandboxFrame/ReadLiveSandboxFrameInternal must propagate int?.");
        });

        run("MR15-Alpha-5: Batch #5 (35 entries / 44 sites) clears all empty catches, obeys line caps, preserves LF/CRLF, and stays C# 7.3 / net472 clean", () =>
        {
            string root = FindRepoRoot();
            var batch5 = new (string Rel, int MinCalls, int MaxLines, bool ExpectCrlf)[]
            {
                ("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs", 17, 800, false),
                ("src/HumankindLLMBridge/NativeDescriptorEffectFormatter.cs", 11, 950, false),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.cs", 18, 950, true)
            };
            foreach (var item in batch5)
            {
                string raw = ReadRepo(root, item.Rel);
                int cdCount = Regex.Matches(raw, @"CaptureDiagnostics\.Unavailable\s*\(\s*\)\s*;").Count;
                Assert(cdCount >= item.MinCalls, $"{item.Rel} expected >= {item.MinCalls} CaptureDiagnostics.Unavailable() calls, got {cdCount}.");
                Assert(!HasSilentCatch(raw), $"{item.Rel} still contains a silent/empty catch block.");
            }

            var hygiene = new (string Rel, int MaxLines, bool ExpectCrlf, bool StrictCs73)[]
            {
                ("src/HumankindLLMBridge/Orders/CongressOrders.cs", 960, false, true),
                ("src/HumankindLLMBridge/Orders/MilitaryAndCombatOrders.cs", 960, true, true),
                ("src/HumankindLLMBridge/Orders/CombatAndAirPreviews.Nuclear.cs", 960, false, true),
                ("src/HumankindArena.Contracts/MatchRulesModels.cs", 960, false, true),
                ("src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs", 960, false, true),
                ("src/HumankindLLMBridge/SnapshotSyncHook.LateUpdate.cs", 960, false, true),
                ("src/HumankindLLMBridge/SnapshotSyncHook.cs", 960, false, true),
                ("src/HumankindLLMBridge/SnapshotSyncHook.SingleSeat.cs", 960, false, true),
                ("src/HumankindLLMBridge/Extractors/SandboxCostCache.cs", 960, false, true),
                ("src/HumankindLLMBridge/Extractors/LateSocietyEconomyExtractor.cs", 800, false, true),
                ("src/HumankindLLMBridge/NativeDescriptorEffectFormatter.cs", 950, false, true),
                ("src/HumankindLLMBridge/SandboxLegalityAccess.cs", 950, true, true),
                ("src/HumankindArena.Orchestrator/Tests/MR15BridgeDlc6NuclearAndPurityTests.cs", 1000, false, false)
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
