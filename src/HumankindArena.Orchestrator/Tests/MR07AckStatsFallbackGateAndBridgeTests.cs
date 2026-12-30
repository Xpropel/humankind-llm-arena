using System.Reflection;
using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// MR-07 Alpha verification suite:
/// 1) MR06 P1-3: BattleAckShimStatsDto Order 153 retry/initial/unique/max-per-uid telemetry
///    and once-per-uid warning latches via BattleAckOrder153Tracker and ZeroRenderBattleAckShim
/// 2) MR06 P2-1 / MR-06b: ArmyCursorScope and ArmyCursorWire accept omitted and null
///    penultimate/ranged while still rejecting invalid explicit non-null values and duplicate keys
/// 3) MR06 P1-2: FallbackAudit ClassifyDomain, allowlist maxCount/expressionContains pinning,
///    domain default string detection, [NativeSentinel] coalesce handling, and loud Python scan errors
/// 4) PlayerScope MR-07 null-vs-sentinel contracts + hidden MR-06 sites (V065*, SettlementSpawnFacts)
/// 5) Bridge MR-07 purge hygiene across all 20 assigned Bridge files
/// </summary>
public static class MR07AckStatsFallbackGateAndBridgeTests
{
    public static void Register(Action<string, Action> run)
    {
        static void Assert(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static void AssertThrowsPlayerInput(Action action, string message)
        {
            try
            {
                action();
            }
            catch (PlayerInputError)
            {
                return;
            }
            throw new InvalidOperationException(message);
        }

        static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "docs", "FallbackAuditAllowlist.json")) &&
                    File.Exists(Path.Combine(dir.FullName, "tools", "PlayerDataAudit", "FallbackAudit.cs")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate repo root containing docs/FallbackAuditAllowlist.json.");
        }

        static EmpireCompleteHumanView SampleArmyCursorView(int seat = 1, int frame = 22)
        {
            var view = new EmpireCompleteHumanView
            {
                Meta = new TurnMetaAndVictoryState
                {
                    GameId = "game-mr07",
                    LoadId = "load-mr07",
                    Turn = 10,
                    SandboxFrame = frame,
                    EmpireIndex = seat,
                    IsAlive = true,
                    IsReady = false,
                    WorldWidth = 5,
                    WorldHeight = 1,
                    NumberOfMajorEmpires = 2,
                    BridgeVersion = ArenaRelease.Current
                },
                UnavailableSections = new List<string>()
            };
            view.Map.HexTilesIncluded = true;
            view.Map.TotalWorldTiles = 5;
            view.Map.ExploredHexTiles = Enumerable.Range(0, 5)
                .Select(i => new HexTileCompleteState
                {
                    TileIndex = i,
                    Column = i,
                    Row = 0,
                    VisibilityState = "LiveVisible"
                })
                .ToList();
            view.Military.OwnArmies = new List<ArmyCompleteState>
            {
                new ArmyCompleteState
                {
                    ArmyGuid = 11UL,
                    TileIndex = 0,
                    Column = 0,
                    Row = 0,
                    OwnerEmpireIndex = seat,
                    UnitsTotalCount = 3,
                    Units = new List<UnitCompleteState>
                    {
                        new UnitCompleteState { UnitGuid = 4UL },
                        new UnitCompleteState { UnitGuid = 7UL },
                        new UnitCompleteState { UnitGuid = 9UL }
                    }
                }
            };
            return view;
        }

        static Dictionary<string, string?> BaseWireInput() =>
            new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            {
                ["armyGuid"] = "11",
                ["expectedOrigin"] = "0",
                ["fromFrame"] = "22",
                ["observedRoster"] = "4,7,9",
                ["unitGuids"] = "7,4",
                ["cursor"] = "Move",
                ["tileIndex"] = "2",
                ["acceptConditions"] = "None"
            };

        run("MR07-01 (P1-3): BattleAckShimStatsDto exposes Order 153 retry telemetry and warns once per uid", () =>
        {
            Type statsType = typeof(BattleAckShimStatsDto);
            Assert(statsType.GetProperty("Order153InitialCount")?.PropertyType == typeof(long),
                "BattleAckShimStatsDto.Order153InitialCount must be long.");
            Assert(statsType.GetProperty("Order153RetryCount")?.PropertyType == typeof(long),
                "BattleAckShimStatsDto.Order153RetryCount must be long.");
            Assert(statsType.GetProperty("Order153UniqueOrderCount")?.PropertyType == typeof(long),
                "BattleAckShimStatsDto.Order153UniqueOrderCount must be long.");
            Assert(statsType.GetProperty("MaxOrder153PostsPerUid")?.PropertyType == typeof(int),
                "BattleAckShimStatsDto.MaxOrder153PostsPerUid must be int.");
            Assert(statsType.GetProperty("CountsByOrderId")?.PropertyType == typeof(Dictionary<string, long>),
                "BattleAckShimStatsDto.CountsByOrderId must remain intact for backward compatibility.");

            var tracker = new BattleAckOrder153Tracker();
            tracker.RecordPost(5064UL, 288UL, isRetry: false, out int p1, out int r1, out bool w1);
            Assert(p1 == 1 && r1 == 0 && !w1, "Initial post must not trigger retry warning.");

            tracker.RecordPost(5064UL, 288UL, isRetry: true, out int p2, out int r2, out bool w2);
            Assert(p2 == 2 && r2 == 1 && !w2, "Retry #1 must not trigger retry warning threshold >= 2.");

            tracker.RecordPost(5064UL, 288UL, isRetry: true, out int p3, out int r3, out bool w3);
            Assert(p3 == 3 && r3 == 2 && w3, "Retry #2 must trigger exactly one retry warning.");

            tracker.RecordPost(5064UL, 288UL, isRetry: true, out int p4, out int r4, out bool w4);
            Assert(p4 == 4 && r4 == 3 && !w4, "Retry #3 must stay suppressed after once-only warning latch.");

            // Second network member initial post on same uid increments posts without bumping retries.
            tracker.RecordPost(5064UL, 289UL, isRetry: false, out _, out _, out bool w289a);
            tracker.RecordPost(5064UL, 289UL, isRetry: false, out int p289b, out int r289b, out bool w289b);
            Assert(!w289a && !w289b && p289b == 2 && r289b == 0,
                "Separate network member initial posts must not count as retries.");

            tracker.RecordPost(5065UL, 288UL, isRetry: false, out _, out _, out _);

            Assert(tracker.ShouldWarnStuck(5064UL, 288UL), "First stuck threshold crossing must warn once.");
            Assert(!tracker.ShouldWarnStuck(5064UL, 288UL), "Subsequent stuck polls for same uid must not spam logs.");
            Assert(tracker.ShouldWarnStuck(5065UL, 288UL), "Different battleGuid with same orderUid must track independently.");

            var dto = new BattleAckShimStatsDto();
            tracker.ApplyTo(dto);
            Assert(dto.Order153InitialCount == 4 &&
                   dto.Order153RetryCount == 3 &&
                   dto.Order153UniqueOrderCount == 3 &&
                   dto.MaxOrder153PostsPerUid == 4,
                $"Unexpected tracker DTO values: init={dto.Order153InitialCount}, retry={dto.Order153RetryCount}, unique={dto.Order153UniqueOrderCount}, max={dto.MaxOrder153PostsPerUid}.");

            tracker.ResetPerLoadScope();
            Assert(tracker.ShouldWarnStuck(5064UL, 288UL), "Load scope reset must clear per-load warning latches.");
            Assert(tracker.InitialCount == 4 && tracker.RetryCount == 3 && tracker.UniqueOrderCount == 3 && tracker.MaxPostsPerUid == 4,
                "Load scope reset must preserve cumulative stats matching Order153ClientAckCount.");

            string root = FindRepoRoot();
            string shim = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Orders", "ZeroRenderBattleAckShim.cs"));
            Assert(shim.Contains("Order153Tracker.RecordPost(", StringComparison.Ordinal) &&
                   shim.Contains("Order153Tracker.ApplyTo(dto);", StringComparison.Ordinal) &&
                   shim.Contains("Order 153 retry threshold reached", StringComparison.Ordinal) &&
                   shim.Contains("Order 153 stuck threshold exceeded", StringComparison.Ordinal) &&
                   shim.Contains("CountsByOrderId = counts", StringComparison.Ordinal) &&
                   !shim.Contains("_order153RetryCount", StringComparison.Ordinal),
                "ZeroRenderBattleAckShim must wire Order153Tracker telemetry and once-only warnings.");
        });

        run("MR07-02 (P2-1 / MR-06b): ArmyCursorScope and ArmyCursorWire accept omitted/null optional fields and reject invalid explicit values", () =>
        {
            EmpireCompleteHumanView view = SampleArmyCursorView();

            var omitted = BaseWireInput();
            ArmyCursorSelection qOmitted = ArmyCursorWire.Read(omitted!, 1, "game-mr07", "load-mr07", 10, out string accOmitted);
            Assert(accOmitted == "None" && qOmitted.Penultimate == null && qOmitted.Ranged == null && qOmitted.Bound(view),
                "Omitted penultimate/ranged must be accepted by ArmyCursorWire and ArmyCursorScope.");

            var explicitNull = BaseWireInput();
            explicitNull["penultimate"] = null;
            explicitNull["ranged"] = null;
            ArmyCursorSelection qNull = ArmyCursorWire.Read(explicitNull!, 1, "game-mr07", "load-mr07", 10, out _);
            Assert(qNull.Penultimate == null && qNull.Ranged == null && qNull.Bound(view),
                "Explicit null penultimate/ranged must be accepted by ArmyCursorWire and ArmyCursorScope.");

            var legacyDefault = BaseWireInput();
            legacyDefault["penultimate"] = "-1";
            legacyDefault["ranged"] = "false";
            ArmyCursorSelection qLegacy = ArmyCursorWire.Read(legacyDefault!, 1, "game-mr07", "load-mr07", 10, out _);
            Assert(qLegacy.Penultimate == -1 && qLegacy.Ranged == false && qLegacy.Bound(view),
                "Explicit -1/false must remain accepted by ArmyCursorWire and ArmyCursorScope.");

            foreach (var invalid in new (string Key, string? Value)[]
            {
                ("penultimate", "2"),
                ("penultimate", "-2"),
                ("penultimate", ""),
                ("penultimate", "null"),
                ("ranged", "true"),
                ("ranged", "0"),
                ("ranged", ""),
                ("armyGuid", null),
                ("extraKey", "1")
            })
            {
                var bad = BaseWireInput();
                bad[invalid.Key] = invalid.Value;
                AssertThrowsPlayerInput(
                    () => ArmyCursorWire.Read(bad!, 1, "game-mr07", "load-mr07", 10, out _),
                    $"ArmyCursorWire must reject {invalid.Key}={invalid.Value ?? "<null>"}.");
            }

            var dupCase = BaseWireInput();
            dupCase["Penultimate"] = null;
            AssertThrowsPlayerInput(
                () =>
                {
                    var pairs = new List<KeyValuePair<string, string?>>(dupCase)
                    {
                        new KeyValuePair<string, string?>("penultimate", "-1")
                    };
                    var map = new DuplicateKeyStubDictionary(pairs);
                    ArmyCursorWire.Read(map!, 1, "game-mr07", "load-mr07", 10, out _);
                },
                "ArmyCursorWire must reject duplicate case-variant penultimate keys even when one is null.");

            // Direct ArmyCursorScope checks: visible tile 2 (same as dest) and -2 must be rejected; visible adjacent tile 1 passes.
            qOmitted.Penultimate = 2;
            Assert(!qOmitted.Bound(view), "ArmyCursorScope must reject explicit penultimate=2 equal to target.");
            qOmitted.Penultimate = -2;
            Assert(!qOmitted.Bound(view), "ArmyCursorScope must reject explicit penultimate=-2.");
            qOmitted.Penultimate = null;
            qOmitted.Ranged = true;
            Assert(!qOmitted.Bound(view), "ArmyCursorScope must reject explicit ranged=true.");
            qOmitted.Ranged = false;
            Assert(qOmitted.Bound(view), "ArmyCursorScope must accept penultimate=null with ranged=false.");

            // StrictInput itself remains strict on null dictionary values for all other callers.
            AssertThrowsPlayerInput(
                () => StrictInput.Parameters(new Dictionary<string, string?> { ["armyGuid"] = null }!),
                "StrictInput.Parameters must keep rejecting null parameter values globally.");
        });

        run("MR07-03 (P1-2): FallbackAudit hardens ClassifyDomain, maxCount/expressionContains pinning, and loud Python scan errors", () =>
        {
            string root = FindRepoRoot();
            string Read(string rel) => File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));

            string auditCs = Read("tools/PlayerDataAudit/FallbackAudit.cs");
            string allowlistCs = Read("tools/PlayerDataAudit/FallbackAudit.Allowlist.cs");
            string buildPs1 = Read("scripts/Build-Arena.ps1");

            foreach (string token in new[]
            {
                "v065followuprenderfacts",
                "v065renderfacts",
                "latewartelemetry",
                "statediffverifier",
                "settlementspawnfacts",
                "militarydiffverifier"
            })
            {
                Assert(auditCs.Contains(token, StringComparison.Ordinal),
                    $"FallbackAudit.ClassifyDomain must classify '{token}' outside Platform.");
            }

            Assert(auditCs.Contains("ExitPythonScanError = 18", StringComparison.Ordinal) &&
                   auditCs.Contains("TryScanPythonFiles(", StringComparison.Ordinal) &&
                   auditCs.Contains("DomainDefaultStrings", StringComparison.Ordinal) &&
                   auditCs.Contains("HasNativeSentinelAttribute(enclosingMethod.AttributeLists)", StringComparison.Ordinal),
                "FallbackAudit.cs must expose ExitPythonScanError, expanded DomainDefaultStrings, and [NativeSentinel] coalesce handling.");

            int violationIdx = auditCs.IndexOf("if (opts.Mode == \"strict\" && (unallowlistedViolations > 0 || maxCountMessages.Count > 0))", StringComparison.Ordinal);
            int staleIdx = auditCs.IndexOf("if (staleEntries.Count > 0)", StringComparison.Ordinal);
            Assert(violationIdx >= 0 && staleIdx > violationIdx,
                "FallbackAudit must exit 16 on unallowlisted/maxCount/expressionContains violations before exit 17 stale check.");

            Assert(allowlistCs.Contains("\"maxCount\"", StringComparison.Ordinal) &&
                   allowlistCs.Contains("\"expressionContains\"", StringComparison.Ordinal) &&
                   allowlistCs.Contains("MAXCOUNT EXCEEDED", StringComparison.Ordinal) &&
                   allowlistCs.Contains("TestDomainAndAllowlistPinning", StringComparison.Ordinal) &&
                   !allowlistCs.Contains("Process.Start(", StringComparison.Ordinal) &&
                   !allowlistCs.Contains("StandardOutput.ReadToEnd(", StringComparison.Ordinal) &&
                   allowlistCs.Contains("Python AST subprocess retired", StringComparison.Ordinal) &&
                   !allowlistCs.Contains("// Try next Python executable name.", StringComparison.Ordinal),
                "FallbackAudit.Allowlist.cs must pin maxCount/expressionContains and retire Python AST subprocess cleanly.");

            Assert(buildPs1.Contains("--fallback-audit", StringComparison.Ordinal) &&
                   buildPs1.Contains("--mode strict", StringComparison.Ordinal),
                "Build-Arena.ps1 must keep --fallback-audit --mode strict gate enabled.");
        });

        run("MR07-04: PlayerScope MR-07 null-vs-sentinel contracts and hidden MR-06 site fixes", () =>
        {
            static void AssertHasNativeSentinel(MethodInfo? mi, string label)
            {
                Assert(mi != null && mi.GetCustomAttribute<NativeSentinelAttribute>() != null,
                    $"{label} must carry [NativeSentinel].");
            }

            Type dipRules = typeof(DiplomaticViewerRules);
            AssertHasNativeSentinel(dipRules.GetMethod("SigningMoneyCost"), "SigningMoneyCost");
            AssertHasNativeSentinel(dipRules.GetMethod("DemandWarScoreCost"), "DemandWarScoreCost");
            AssertHasNativeSentinel(typeof(ViewerCultureChoiceTimeline).GetMethod("Observe"), "ViewerCultureChoiceTimeline.Observe");
            AssertHasNativeSentinel(typeof(ViewerMapProjection).GetMethod("ObservedOwner"), "ViewerMapProjection.ObservedOwner");

            Assert(DiplomaticViewerRules.SigningMoneyExact(0, new MajorDiplomaticRelationDto(), "SignAgreement") == null &&
                   DiplomaticViewerRules.SigningMoneyCost(0, new MajorDiplomaticRelationDto(), "SignAgreement") == -1f,
                "SigningMoneyExact must stay null while legacy float wrapper returns -1f.");

            Assert(ViewerMapProjection.ObservedOwner(null, 0, true) == null &&
                   ViewerMapProjection.ObservedOwner(false, byte.MaxValue, false) == -1 &&
                   ViewerMapProjection.ObservedOwner(true, 1, true) == 1,
                "ObservedOwner must distinguish unknown (null) from unclaimed (-1) and known owner.");

            var timeline = new ViewerCultureChoiceTimeline();
            Assert(timeline.Observe("g", 0, 1, "CultA", 5) == 5 &&
                   timeline.Observe("g", 0, 1, "", 6) == -1,
                "ViewerCultureChoiceTimeline.Observe contract mismatch.");

            // GrievanceBatch fails closed when NumberOfUsableGrievances is null.
            var gView = SampleArmyCursorView();
            gView.Diplomacy.GrievanceViewerEmpireIndex = 1;
            gView.Diplomacy.Grievances = new List<GrievanceDto>();
            gView.Diplomacy.MajorRelations = new List<MajorDiplomaticRelationDto>
            {
                new MajorDiplomaticRelationDto
                {
                    OtherEmpireIndex = 0,
                    IsAtWar = false,
                    DiplomaticState = "Peace",
                    GrievanceOpportunities = new List<GrievanceOpportunityDto>
                    {
                        new GrievanceOpportunityDto
                        {
                            Action = GrievanceBatch.Demand,
                            GrievanceIndex = 1,
                            IsAvailable = true,
                            BatchAvailable = true,
                            FailureFlags = "None",
                            NumberOfUsableGrievances = null
                        }
                    }
                }
            };
            Assert(GrievanceBatch.Read(gView, 0, GrievanceBatch.Demand) == null,
                "GrievanceBatch must fail closed when NumberOfUsableGrievances is null.");

            // V065RenderFacts.ResolveSiegeMilitia handles null counts safely (internal helper in CliHost).
            var v065RenderType = typeof(V065FollowupRenderFacts).Assembly.GetType("HumankindArena.CliHost.V065RenderFacts", throwOnError: true)!;
            var resolveMilitia = v065RenderType.GetMethod("ResolveSiegeMilitia", BindingFlags.Public | BindingFlags.Static)!;
            var (mCount, mMax) = (ValueTuple<int, float>)resolveMilitia.Invoke(null, new object[] { new SiegeSummaryDto() })!;
            Assert(mCount == -1 && mMax == -1f, "ResolveSiegeMilitia must return (-1, -1) on missing counts.");
            var (mCount2, mMax2) = (ValueTuple<int, float>)resolveMilitia.Invoke(null, new object[] { new SiegeSummaryDto { MilitiaUnitsCount = 4, MilitiaMaximumSize = 6f } })!;
            Assert(mCount2 == 4 && mMax2 == 6f, "ResolveSiegeMilitia must preserve observed militia counts.");

            // V065FollowupRenderFacts.BuildBattleReportPanelLines handles null view safely.
            var reportLines = V065FollowupRenderFacts.BuildBattleReportPanelLines(
                new BattleCompleteState { Report = new BattleReportDto { Available = false } },
                (EmpireCompleteHumanView?)null);
            Assert(reportLines != null, "BuildBattleReportPanelLines must handle null view cleanly.");

            string root = FindRepoRoot();
            string v065Helpers = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065FollowupRenderFacts.Helpers.cs"));
            string v065Render = File.ReadAllText(Path.Combine(root, "src", "HumankindArena.CliHost", "Panels", "V065RenderFacts.cs"));
            string spawnFacts = File.ReadAllText(Path.Combine(root, "src", "HumankindLLMBridge", "Extractors", "SettlementSpawnFacts.cs"));
            Assert(!v065Helpers.Contains("view?.Meta?.EmpireIndex ?? -1", StringComparison.Ordinal) &&
                   !v065Render.Contains("siege.MilitiaUnitsCount ?? -1", StringComparison.Ordinal) &&
                   spawnFacts.Contains("private static int? GetCurrentSpawnTileIndex(", StringComparison.Ordinal),
                "Hidden MR06 P1-2 sites must remain purged.");
        });

        run("MR07-05: All 20 Bridge MR-07 files are purged of MUST_PURGE coalesce/sentinel patterns", () =>
        {
            string root = FindRepoRoot();
            string[] bridgeFiles =
            {
                "src/HumankindLLMBridge/Extractors/CongressFacts.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyActionCostFacts.cs",
                "src/HumankindLLMBridge/Extractors/DiplomacyAndMinorExtractor.cs",
                "src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs",
                "src/HumankindLLMBridge/Extractors/MatchRulesExtractor.cs",
                "src/HumankindLLMBridge/Extractors/ReligionTenetFacts.cs",
                "src/HumankindLLMBridge/Extractors/SocietyWondersEventsExtractor.WondersProjects.cs",
                "src/HumankindLLMBridge/LlmTurnBarrierController.cs",
                "src/HumankindLLMBridge/NotificationPayload.cs",
                "src/HumankindLLMBridge/Orders/ConsulateOrders.cs",
                "src/HumankindLLMBridge/Orders/EmpireAndSocietyPreviews.Society.cs",
                "src/HumankindLLMBridge/Orders/FieldOperations.cs",
                "src/HumankindLLMBridge/Orders/Mr03NativeExtrasPreviews.cs",
                "src/HumankindLLMBridge/Orders/NativeExtrasPreviews.cs",
                "src/HumankindLLMBridge/Orders/OrderExecutor.Ownership.cs",
                "src/HumankindLLMBridge/Orders/OrderExecutorCore.cs",
                "src/HumankindLLMBridge/Orders/OwnDeploymentEndObserver.cs",
                "src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs",
                "src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs",
                "src/HumankindLLMBridge/ScenarioPreparation.cs"
            };
            var badCoalesce = new Regex(@"\?\?\s*(-1[fmdL]?|0UL|0L|0u|0[fmd]?|true|false)\b|\.GetValueOrDefault\(\)");
            foreach (string rel in bridgeFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"Missing Bridge file: {rel}");
                string[] lines = File.ReadAllLines(full);
                Assert(lines.Length <= 1000, $"Bridge file exceeds 1000 lines ({lines.Length}): {rel}");
                for (int i = 0; i < lines.Length; i++)
                {
                    string trimmed = lines[i].Trim();
                    if (trimmed.StartsWith("//", StringComparison.Ordinal))
                        continue;
                    if (badCoalesce.IsMatch(lines[i]))
                    {
                        bool isBoundsLen = lines[i].Contains(".Length??0", StringComparison.Ordinal) ||
                                           lines[i].Contains(".Length ?? 0", StringComparison.Ordinal);
                        Assert(isBoundsLen, $"Unexpected coalesce in {rel}:{i + 1}: {trimmed}");
                    }
                }
            }
        });
    }

    private sealed class DuplicateKeyStubDictionary : IDictionary<string, string?>
    {
        private readonly List<KeyValuePair<string, string?>> _items;
        public DuplicateKeyStubDictionary(List<KeyValuePair<string, string?>> items) => _items = items;
        public string? this[string key] { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public ICollection<string> Keys => _items.Select(x => x.Key).ToList();
        public ICollection<string?> Values => _items.Select(x => x.Value).ToList();
        public int Count => _items.Count;
        public bool IsReadOnly => true;
        public void Add(string key, string? value) => throw new NotSupportedException();
        public void Add(KeyValuePair<string, string?> item) => throw new NotSupportedException();
        public void Clear() => throw new NotSupportedException();
        public bool Contains(KeyValuePair<string, string?> item) => _items.Contains(item);
        public bool ContainsKey(string key) => _items.Any(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));
        public void CopyTo(KeyValuePair<string, string?>[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);
        public IEnumerator<KeyValuePair<string, string?>> GetEnumerator() => _items.GetEnumerator();
        public bool Remove(string key) => throw new NotSupportedException();
        public bool Remove(KeyValuePair<string, string?> item) => throw new NotSupportedException();
        public bool TryGetValue(string key, out string? value) { value = null; return false; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
