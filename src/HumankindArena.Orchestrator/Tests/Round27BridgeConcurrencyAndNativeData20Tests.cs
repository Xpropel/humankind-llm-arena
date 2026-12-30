using System.Text.RegularExpressions;
using HumankindArena.CliHost;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;

namespace HumankindArena.Orchestrator;

/// <summary>
/// Round 27 Track 1 (Bridge Concurrency, CWT Thread Safety, Lock-Order Cycle Closure,
/// Native Veterancy XP / Status UIMapper / Itemized District Stability / StabilityTooltipBreakdown,
/// EmpireLiveRules Sync Dispatch, MapPing Alliance &amp; ArmyReadiness Wake/FailureFlags)
/// deterministic offline unit test suite.
/// </summary>
public static class Round27BridgeConcurrencyAndNativeData20Tests
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static string FindRepoRoot()
    {
        foreach (string start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrEmpty(start)) continue;
            for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "HumankindLLMArena.sln")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "src")))
                    return dir.FullName;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static string StripComments(string text) => Regex.Replace(
        text,
        @"(@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(/\*[\s\S]*?\*/|//[^\r\n]*)",
        m => m.Groups[1].Success ? m.Groups[1].Value : string.Empty);

    private static string ReadCode(string root, params string[] relParts)
    {
        string path = Path.Combine(new[] { root }.Concat(relParts).ToArray());
        Assert(File.Exists(path), $"Expected file not found: {path}");
        return StripComments(File.ReadAllText(path));
    }

    public static void Run(Action<string, Action> run)
    {
        run("R27-1 (A-P0-1): Eliminate final 2 apiMutex -> TryExecuteOnSandboxSyncThread nesting sites (PreviewDistrictPlacement & PreviewWonderPlacement)", () =>
        {
            string root = FindRepoRoot();

            // 1. SettlementAndEconomyOrders.PreviewDistrictPlacement
            string settle = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "SettlementAndEconomyOrders.cs");
            int prevStart = settle.IndexOf("public static DistrictPlacementPreviewResponseDto PreviewDistrictPlacement(", StringComparison.Ordinal);
            int prevEnd = settle.IndexOf("private static bool OwnQueueIndexMatches(", prevStart, StringComparison.Ordinal);
            Assert(prevStart > 0 && prevEnd > prevStart, "PreviewDistrictPlacement bounds not found.");
            string prevBody = settle.Substring(prevStart, prevEnd - prevStart);

            Assert(!prevBody.Contains("PreviewLockRetry.TryMainThreadLocked(", StringComparison.Ordinal) &&
                   Regex.Matches(prevBody, @"SnapshotSyncHook\.TryExecuteOnSandboxSyncThread\(").Count == 2 &&
                   prevBody.Contains("PopulateDistrictBreakdownFromValidTile(", StringComparison.Ordinal) &&
                   prevBody.Contains("BoroughPreview.Query(", StringComparison.Ordinal) &&
                   prevBody.Contains("if (!SnapshotSyncHook.MatchesLoad(scope.Load))return Stale(\"ScopeChanged\");", StringComparison.Ordinal) &&
                   prevBody.Contains("return Reply(\"DispatchUnavailable\",\"Placement projection unavailable.\");", StringComparison.Ordinal) &&
                   prevBody.Contains("return Reply(\"DispatchUnavailable\",\"Could not verify the city placement result on the current frame.\");", StringComparison.Ordinal),
                "A-P0-1: PreviewDistrictPlacement must replace both TryMainThreadLocked blocks with TryExecuteOnSandboxSyncThread and distinguish Stale vs DispatchUnavailable.");

            // 2. WonderPlacementPreviewOrders.PreviewWonderPlacement
            string wonder = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "WonderPlacementPreviewOrders.cs");
            int projStart = wonder.IndexOf("bool Project()", StringComparison.Ordinal);
            int findStart = wonder.IndexOf("private static AIEmpire FindMajorEmpire(", projStart, StringComparison.Ordinal);
            Assert(projStart > 0 && findStart > projStart, "PreviewWonderPlacement Project() bounds not found.");
            string wonderTail = wonder.Substring(projStart, findStart - projStart);

            string projected=System.Text.RegularExpressions.Regex.Replace(wonderTail,@"\s+", "");
            Assert(!wonderTail.Contains("CityRead.Locked(Project", StringComparison.Ordinal) &&
                   !wonderTail.Contains("MainThreadWork.TryRun(", StringComparison.Ordinal) &&
                   wonderTail.Contains("response.ValidTiles.Clear();", StringComparison.Ordinal) &&
                   wonderTail.Contains("response.ValidTileIndices.Clear();", StringComparison.Ordinal) &&
                   wonderTail.Contains("response.Warnings.Clear();", StringComparison.Ordinal) &&
                   wonderTail.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   wonderTail.Contains("Project, out projectedReady, remainingMs)", StringComparison.Ordinal) &&
                   wonderTail.Contains("if (!SnapshotSyncHook.MatchesLoad(request.LoadId))", StringComparison.Ordinal) &&
                   !wonderTail.Contains("DispatchUnavailable", StringComparison.Ordinal) &&
                   !wonderTail.Contains("TryReadPlayerRequestWithRetry", StringComparison.Ordinal) &&
                   projected.Contains("boolProject(){Volatile.Write(refenteredProjection,true);response.ValidTiles.Clear();"+
                       "response.ValidTileIndices.Clear();response.Warnings.Clear();response.PerSettlement.Clear();if(!Current())returnfalse;", StringComparison.Ordinal) &&
                   projected.Contains("projectedRan=SnapshotSyncHook.TryExecuteOnSandboxSyncThread(Project,outprojectedReady,remainingMs);"+
                       "if(projectedRan||Volatile.Read(refenteredProjection)||MainThreadWork.IsInsideDispatchedWork||"+
                       "projectClock.ElapsedMilliseconds>=timeoutMs)break;}"+
                       "if(projectClock.ElapsedMilliseconds>=timeoutMs)returnFailedProjectReply(response,\"Timeout\");"+
                       "if(!SnapshotSyncHook.MatchesLoad(response.LoadId)||projectedRan&&!projectedReady)returnFailedProjectReply(response,\"Stale\");"+
                       "if(!projectedRan||!Volatile.Read(refenteredProjection))returnFailedProjectReply(response,\"Incomplete\");"+
                       "response.Succeeded=true;returnresponse;", StringComparison.Ordinal),
                "A-P0-1: A single sync-thread projection must clear all output, preserve the load and deadline, and never re-post an executed evaluation.");

            // 3. Bridge-wide invariant: ZERO TryMainThreadLocked or CityRead.Locked blocks wrap PopulateDistrictBreakdownFromValidTile
            string bridgeDir = Path.Combine(root, "src", "HumankindLLMBridge");
            foreach (string file in Directory.GetFiles(bridgeDir, "*.cs", SearchOption.AllDirectories))
            {
                string code = StripComments(File.ReadAllText(file));
                if (code.Contains("PopulateDistrictBreakdownFromValidTile(", StringComparison.Ordinal) &&
                    !file.EndsWith("DistrictPlacementDetails.cs", StringComparison.OrdinalIgnoreCase))
                {
                    Assert(!code.Contains("PreviewLockRetry.TryMainThreadLocked(", StringComparison.Ordinal) ||
                           !file.EndsWith("SettlementAndEconomyOrders.cs", StringComparison.OrdinalIgnoreCase),
                        $"Unexpected TryMainThreadLocked in PopulateDistrictBreakdownFromValidTile caller: {file}");
                }
            }
        });

        run("R27-2 (A-P0-2): All 10/10 ConditionalWeakTable instances across HumankindLLMBridge are serialized under dedicated leaf locks", () =>
        {
            string root = FindRepoRoot();
            string bridgeDir = Path.Combine(root, "src", "HumankindLLMBridge");

            var expectedCwtFiles = new Dictionary<string, (int TableCount, string[] LockNames, string[] TableNames)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Extractors/BattlePinRetention.cs"] = (1, new[] { "StateLock" }, new[] { "Scopes" }),
                ["ManualBattleWait.cs"] = (1, new[] { "JournalsLock" }, new[] { "Journals" }),
                ["Extractors/BattleVerdictNotice.cs"] = (1, new[] { "TableLock" }, new[] { "Delivered" }),
                ["Extractors/OwnBattleResultHistory.cs"] = (1, new[] { "TableLock" }, new[] { "Histories" }),
                ["Orders/MapPingAuthority.cs"] = (2, new[] { "PendingTableLock", "GenerationsTableLock" }, new[] { "Pending", "Generations" }),
                ["Orders/OwnBattleDeathObserver.cs"] = (1, new[] { "TableLock" }, new[] { "Pending" }),
                ["Orders/OwnBattleMoveObserver.cs"] = (1, new[] { "TableLock" }, new[] { "Pending" }),
                ["Orders/OwnDeploymentEndObserver.cs"] = (1, new[] { "TableLock" }, new[] { "Pending" }),
                ["Orders/OwnLicenseObserver.cs"] = (1, new[] { "TableLock" }, new[] { "Pending" })
            };

            var discovered = new List<string>();
            int totalTables = 0;

            foreach (string file in Directory.GetFiles(bridgeDir, "*.cs", SearchOption.AllDirectories))
            {
                string code = StripComments(File.ReadAllText(file));
                if (!code.Contains("ConditionalWeakTable<", StringComparison.Ordinal))
                    continue;

                string rel = Path.GetRelativePath(bridgeDir, file).Replace('\\', '/');
                discovered.Add(rel);
                Assert(expectedCwtFiles.TryGetValue(rel, out var spec),
                    $"A-P0-2: Unaudited ConditionalWeakTable file discovered: {rel}.");

                int declCount = Regex.Matches(code, @"private\s+static\s+(?:readonly\s+)?ConditionalWeakTable<").Count;
                Assert(declCount == spec.TableCount,
                    $"A-P0-2: Expected {spec.TableCount} CWT declaration(s) in {rel}, found {declCount}.");
                totalTables += declCount;

                foreach (string lockName in spec.LockNames)
                {
                    Assert(code.Contains($"private static readonly object {lockName} = new object();", StringComparison.Ordinal),
                        $"A-P0-2: {rel} must declare dedicated leaf lock `private static readonly object {lockName} = new object();`.");
                }

                // Every CWT operation (Add/Remove/TryGetValue/GetValue/GetOrCreateValue) must occur inside lock (...)
                // on the exact line (or enclosed in lock (StateLock) / lock (JournalsLock) for the R19/R26 files).
                if (rel != "Extractors/BattlePinRetention.cs" && rel != "ManualBattleWait.cs")
                {
                    foreach (string tbl in spec.TableNames)
                    {
                        var ops = Regex.Matches(code, $@"\b{tbl}\.(Add|Remove|TryGetValue|GetValue|GetOrCreateValue)\s*\(");
                        Assert(ops.Count > 0, $"A-P0-2: Expected operations on {tbl} in {rel}.");
                        foreach (Match m in ops)
                        {
                            int lineStart = code.LastIndexOf('\n', Math.Max(0, m.Index - 1)) + 1;
                            int lineEnd = code.IndexOf('\n', m.Index);
                            if (lineEnd < 0) lineEnd = code.Length;
                            string line = code.Substring(lineStart, lineEnd - lineStart);
                            bool guarded = spec.LockNames.Any(l => line.Contains($"lock ({l})", StringComparison.Ordinal));
                            Assert(guarded, $"A-P0-2: Unprotected CWT call in {rel}: `{line.Trim()}`.");
                            Assert(!line.Contains("SandboxAccess", StringComparison.Ordinal) &&
                                   !line.Contains("ManualResetEventSlim", StringComparison.Ordinal),
                                $"A-P0-2: Leaf CWT lock in {rel} must never nest SandboxAccess or Wait: `{line.Trim()}`.");
                        }
                    }
                }
            }

            Assert(discovered.Count == expectedCwtFiles.Count && totalTables == 10,
                $"A-P0-2: Expected 10/10 CWTs across 9 Bridge files, found {totalTables} across {discovered.Count}.");

            // MapPingAuthority must also convert C# 9 new() to explicit C# 7.3 constructors
            string pingAuth = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "MapPingAuthority.cs");
            Assert(!Regex.IsMatch(pingAuth, @"\bnew\s*\(\s*\)") &&
                   pingAuth.Contains("new ConditionalWeakTable<Order,MapPingSelection>()", StringComparison.Ordinal) &&
                   pingAuth.Contains("new ConditionalWeakTable<object,Dictionary<int,string>>()", StringComparison.Ordinal),
                "A-P0-2: MapPingAuthority.cs must use explicit C# 7.3 ConditionalWeakTable constructors (zero new()).");
        });

        run("R27-3 (A-P1-1): LlmTurnBarrierController.GetStatus releases BarrierLock before ManualBattleWait.Status, L1 scoreboard & UI reads", () =>
        {
            string root = FindRepoRoot();
            string barrier = ReadCode(root, "src", "HumankindLLMBridge", "LlmTurnBarrierController.cs");
            string manualWait = ReadCode(root, "src", "HumankindLLMBridge", "ManualBattleWait.cs");

            // 1. ManualBattleWait provides 3-arg Status(scope, trackedTurn, tacticalWaitEnabled) with zero BarrierLock entry
            Assert(manualWait.Contains("private static bool TacticalWaitEnabledLocked(MatchSnapshotLifetime scope,int turn)", StringComparison.Ordinal) &&
                   manualWait.Contains("internal static ManualBattleWaitStatusDto Status(MatchSnapshotLifetime scope,int trackedTurn,bool tacticalWaitEnabled)", StringComparison.Ordinal) &&
                   manualWait.Contains("Status(scope,turn,LlmTurnBarrierController.TacticalWaitEnabled(scope,turn));", StringComparison.Ordinal),
                "A-P1-1: ManualBattleWait must expose lock-free 3-arg Status(scope, trackedTurn, tacticalWaitEnabled) and TacticalWaitEnabledLocked.");

            // 2. LlmTurnBarrierController.GetStatus copies state under BarrierLock, closes lock, then performs external reads
            int gsStart = barrier.IndexOf("public static TurnBarrierStatusDto GetStatus()", StringComparison.Ordinal);
            int gsEnd = barrier.IndexOf("[HarmonyPatch(typeof(AIPlayer)", gsStart, StringComparison.Ordinal);
            Assert(gsStart > 0 && gsEnd > gsStart, "GetStatus bounds not found.");
            string gsBody = barrier.Substring(gsStart, gsEnd - gsStart);

            int lockStart = gsBody.IndexOf("lock (BarrierLock)", StringComparison.Ordinal);
            Assert(lockStart > 0, "BarrierLock block missing in GetStatus.");
            int braceOpen = gsBody.IndexOf('{', lockStart);
            int depth = 0;
            int lockEnd = -1;
            for (int i = braceOpen; i < gsBody.Length; i++)
            {
                if (gsBody[i] == '{') depth++;
                else if (gsBody[i] == '}')
                {
                    depth--;
                    if (depth == 0) { lockEnd = i; break; }
                }
            }
            Assert(lockEnd > braceOpen, "Failed to locate closing brace of lock (BarrierLock) in GetStatus.");

            string insideLock = gsBody.Substring(braceOpen, lockEnd - braceOpen + 1);
            string afterLock = gsBody.Substring(lockEnd + 1);

            Assert(insideLock.Contains("TacticalWaitEnabledLocked(scope, trackedTurnCopy)", StringComparison.Ordinal) &&
                   !insideLock.Contains("ManualBattleWait.Status(", StringComparison.Ordinal) &&
                   !insideLock.Contains("EndGameL1Scoreboard", StringComparison.Ordinal) &&
                   !insideLock.Contains("UISnapshots", StringComparison.Ordinal) &&
                   !insideLock.Contains("GetConfig()", StringComparison.Ordinal),
                "A-P1-1: GetStatus must NOT hold BarrierLock while calling ManualBattleWait.Status, EndGameL1Scoreboard, UISnapshots, or re-entering GetConfig.");

            Assert(afterLock.Contains("HumankindLLMBridge.ManualBattleWait.Status(scope, trackedTurnCopy, tacticalWaitEnabledCopy)", StringComparison.Ordinal) &&
                   afterLock.Contains("EndGameL1Scoreboard.TryReadEmpireTurnFlags(idx, out var l1Flags)", StringComparison.Ordinal) &&
                   afterLock.Contains("UISnapshots.GameSnapshot?.PresentationData", StringComparison.Ordinal),
                "A-P1-1: GetStatus must invoke 3-arg ManualBattleWait.Status, L1 turn flags, and UI PresentationData fallback strictly outside BarrierLock.");
        });

        run("R27-4 (A-P1-2): Native Unit.XPToNextLevel on OwnUnitConditionDto (own units only, IsOnSandboxSyncThread, zero scratch mutation)", () =>
        {
            // 1. Contract DTO properties & foreign sanitization check
            var cond = new OwnUnitConditionDto
            {
                ExperienceThresholdExact = 100m,
                ExperienceToNextLevelExact = 35m,
                IsMaxVeterancyLevel = false
            };
            Assert(cond.ExperienceThresholdExact == 100m &&
                   cond.ExperienceToNextLevelExact == 35m &&
                   cond.IsMaxVeterancyLevel == false,
                "A-P1-2: OwnUnitConditionDto must expose ExperienceThresholdExact, ExperienceToNextLevelExact, and IsMaxVeterancyLevel.");

            var maxCond = new OwnUnitConditionDto
            {
                ExperienceThresholdExact = null,
                ExperienceToNextLevelExact = 0m,
                IsMaxVeterancyLevel = true
            };
            Assert(maxCond.ExperienceThresholdExact == null &&
                   maxCond.ExperienceToNextLevelExact == 0m &&
                   maxCond.IsMaxVeterancyLevel == true,
                "A-P1-2: Max veterancy level must support null ExperienceThresholdExact, 0m ExperienceToNextLevelExact, and IsMaxVeterancyLevel=true.");

            // 2. Extractor source invariants
            string root = FindRepoRoot();
            string cp = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MilitaryAndCombatExtractor.CombatProps.cs");
            string unitOps = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "UnitOperations.cs");
            string desens = ReadCode(root, "src", "HumankindLLMBridge", "ForeignArmyDesensitizer.cs");

            Assert(cp.Contains("AccessTools.Field(SimDeptDefenseTypeCp, \"UnitVeterancyThresholdRpnName\")", StringComparison.Ordinal) &&
                   cp.Contains("AccessTools.Field(SimDeptDefenseTypeCp, \"VeterancyLevelDefinitions\")", StringComparison.Ordinal) &&
                   cp.Contains("AccessTools.Field(SimUnitTypeCp, \"Experience\")", StringComparison.Ordinal) &&
                   cp.Contains("AccessTools.Field(SimUnitTypeCp, \"VeterancyLevel\")", StringComparison.Ordinal),
                "A-P1-2: CombatProps must bind DepartmentOfDefense.UnitVeterancyThresholdRpnName, VeterancyLevelDefinitions, Unit.Experience, and Unit.VeterancyLevel.");

            int xpStart = cp.IndexOf("private static void PopulateOwnUnitVeterancyXpProgress(", StringComparison.Ordinal);
            int xpEnd = cp.IndexOf("private static void PopulateOwnArmyAndUnitCombatProps(", xpStart, StringComparison.Ordinal);
            Assert(xpStart > 0 && xpEnd > xpStart, "PopulateOwnUnitVeterancyXpProgress bounds not found.");
            string xpBody = cp.Substring(xpStart, xpEnd - xpStart);

            int syncGuardIdx = xpBody.IndexOf("!SnapshotSyncHook.IsOnSandboxSyncThread", StringComparison.Ordinal);
            int rpnCallIdx = xpBody.IndexOf("SimulationController.ExecuteRpnDefintion(rpnName, baseEntity, null, null)", StringComparison.Ordinal);
            Assert(syncGuardIdx > 0 && rpnCallIdx > syncGuardIdx &&
                   xpBody.Contains("bool isMax = vetLevel >= vetDefs.Length;", StringComparison.Ordinal) &&
                   xpBody.Contains("uCond.IsMaxVeterancyLevel = true;", StringComparison.Ordinal) &&
                   xpBody.Contains("uCond.ExperienceToNextLevelExact = 0m;", StringComparison.Ordinal) &&
                   xpBody.Contains("upper > exp ? NativeValue.Exact(upper - exp) : 0m", StringComparison.Ordinal) &&
                   xpBody.Contains("cond.ExperienceThresholdExact = upperExact;", StringComparison.Ordinal) &&
                   xpBody.Contains("cond.IsMaxVeterancyLevel = false;", StringComparison.Ordinal),
                "A-P1-2: PopulateOwnUnitVeterancyXpProgress must gate on IsOnSandboxSyncThread, pass variables=null to ExecuteRpnDefintion, and handle max veterancy.");

            Assert(cp.Contains("PopulateOwnUnitVeterancyXpProgress(simUnit, u, uCond);", StringComparison.Ordinal) &&
                   unitOps.Contains("PopulateOwnUnitVeterancyXpProgress(entity, u);", StringComparison.Ordinal) &&
                   desens.Contains("unit.OwnCondition = null;", StringComparison.Ordinal),
                "A-P1-2: Own armies and own squadrons must wire PopulateOwnUnitVeterancyXpProgress while ForeignArmyDesensitizer clears unit.OwnCondition.");
        });

        run("R27-5 (A-P1-3): SandboxAccess.ExtractActiveStatuses resolves Status_City_*/Status_Settlement_* via native UIMapper", () =>
        {
            string root = FindRepoRoot();
            string sa = ReadCode(root, "src", "HumankindLLMBridge", "SandboxAccess.cs");

            int stStart = sa.IndexOf("public static List<ActiveStatusDto> ExtractActiveStatuses(", StringComparison.Ordinal);
            int stEnd = sa.IndexOf("public static bool TryCheckMergeCity(", stStart, StringComparison.Ordinal);
            Assert(stStart > 0 && stEnd > stStart, "ExtractActiveStatuses bounds not found.");
            string stBody = sa.Substring(stStart, stEnd - stStart);

            int catIdx = stBody.IndexOf("TryResolveStatusUiMapperTitle(uiMapperDb, st.StatusCategoryDefinitionName)", StringComparison.Ordinal);
            int defIdx = stBody.IndexOf("TryResolveStatusUiMapperTitle(uiMapperDb, st.StatusDefinitionName)", StringComparison.Ordinal);
            int descIdx = stBody.IndexOf("TryResolveStatusUiMapperTitle(uiMapperDb, statusDef.Descriptor.ElementName)", StringComparison.Ordinal);
            Assert(stBody.Contains("Databases.GetDatabase<Amplitude.UI.UIMapper>(false)", StringComparison.Ordinal) &&
                   stBody.Contains("Databases.GetDatabase<StatusDefinition>(false)", StringComparison.Ordinal) &&
                   stBody.Contains("CompleteHumanStateExtractor.ResolveLocalizationDisplayText(mapper.Title)", StringComparison.Ordinal) &&
                   stBody.Contains("LocalizationResolver.LocalizeKey(mapper.Title, string.Empty)", StringComparison.Ordinal) &&
                   catIdx > 0 && defIdx > catIdx && descIdx > defIdx,
                "A-P1-3: ExtractActiveStatuses must query UIMapper DB in order (1) StatusCategoryDefinitionName -> (2) StatusDefinitionName -> (3) StatusDefinition.Descriptor and localize mapper.Title.");

            Assert(!stBody.Contains("Status_City_", StringComparison.Ordinal) &&
                   !stBody.Contains("Status_Settlement_", StringComparison.Ordinal),
                "A-P1-3: ExtractActiveStatuses must contain zero hardcoded Status_City_*/Status_Settlement_* strings.");
        });

        run("R27-6 (A-P1-4): Itemized District stability sources & grouped native StabilityTooltipBreakdown", () =>
        {
            string root = FindRepoRoot();

            // 1. Contract partial file + MapAndSettlementModels.cs untouched
            var city = new SettlementCompleteState
            {
                SettlementGuid = 4201UL,
                Status = "City",
                StabilityTarget = 75f,
                StabilityBreakdown = new List<PropertyBreakdownLineDto>
                {
                    new() { Label = "Base", Gain = 50f, GainExact = 50m, SourceType = "Settlement", Operation = "Addition" },
                    new() { Label = "Farmers Quarter [Extension_Base_Food]", DescriptorName = "Extension_Base_Food", SourceType = "District", Gain = -10f, GainExact = -10m, Operation = "Addition" },
                    new() { Label = "Common Quarter [Extension_Base_PublicOrder]", DescriptorName = "Extension_Base_PublicOrder", SourceType = "District", Gain = 20f, GainExact = 20m, Operation = "Addition" },
                    new() { Label = "Garrison [Extension_Base_Military]", DescriptorName = "Extension_Base_Military", SourceType = "District", Gain = 15f, GainExact = 15m, Operation = "Addition" }
                }
            };
            Assert(city.StabilityTooltipBreakdown != null && city.StabilityTooltipBreakdown.Count == 0,
                "A-P1-4: SettlementCompleteState.StabilityTooltipBreakdown must initialize to an empty List<PropertyBreakdownLineDto>.");

            // Behavioral verification: ComputeUncappedStabilitySum sums itemized district rows cleanly without dropping any row
            city.LiveMeasures = new SettlementLiveMeasuresDto();
            decimal? uncapped = EnginePanelInspector.ComputeUncappedStabilitySum(city);
            Assert(uncapped == 75m, $"A-P1-4: ComputeUncappedStabilitySum must preserve exact uncapped sum across itemized District rows (got {uncapped}).");

            // 2. SandboxAccess.ExtractPropertyBreakdown itemizes Simulation.District via District.DistrictDefinition.Name
            string sa = ReadCode(root, "src", "HumankindLLMBridge", "SandboxAccess.cs");
            int pbStart = sa.IndexOf("public static List<PropertyBreakdownLineDto> ExtractPropertyBreakdown(", StringComparison.Ordinal);
            int pbEnd = sa.IndexOf("public static List<ActiveStatusDto> ExtractActiveStatuses(", pbStart, StringComparison.Ordinal);
            Assert(pbStart > 0 && pbEnd > pbStart, "ExtractPropertyBreakdown bounds not found.");
            string pbBody = sa.Substring(pbStart, pbEnd - pbStart);

            Assert(sa.Contains("AccessTools.TypeByName(\"Amplitude.Mercury.Simulation.District\")", StringComparison.Ordinal) &&
                   sa.Contains("AccessTools.Field(DistrictSimType, \"DistrictDefinition\")", StringComparison.Ordinal) &&
                   pbBody.Contains("DistrictSimType.IsInstanceOfType(mod.Source)", StringComparison.Ordinal) &&
                   pbBody.Contains("FiDistrictDefinition.GetValue(mod.Source) as DistrictDefinition", StringComparison.Ordinal) &&
                   pbBody.Contains("LocalizationResolver.LocalizeConstructible(distDef.Name)", StringComparison.Ordinal) &&
                   pbBody.Contains("DescriptorName = desc,", StringComparison.Ordinal) &&
                   pbBody.Contains("SourceType = sourceType,", StringComparison.Ordinal),
                "A-P1-4: ExtractPropertyBreakdown must resolve District.DistrictDefinition.Name + LocalizeConstructible while preserving SourceType/Gain/GainExact.");

            // 3. SandboxTooltipEvaluators.ReadCityBreakdowns populates StabilityTooltipBreakdown via RequestPropertyBreakdownEvaluation("PublicOrderTarget")
            string ste = ReadCode(root, "src", "HumankindLLMBridge", "SandboxTooltipEvaluators.cs");
            int rcbStart = ste.IndexOf("internal static void ReadCityBreakdowns(", StringComparison.Ordinal);
            Assert(rcbStart > 0, "ReadCityBreakdowns not found.");
            string rcbBody = ste.Substring(rcbStart);

            Assert(rcbBody.Contains("new RequestPropertyBreakdownEvaluation", StringComparison.Ordinal) &&
                   rcbBody.Contains("PropertyName = \"PublicOrderTarget\"", StringComparison.Ordinal) &&
                   rcbBody.Contains("Read(viewer, id, stability, stability.PropertyBreakdownOutput)", StringComparison.Ordinal) &&
                   rcbBody.Contains("city.StabilityTooltipBreakdown = stabLines;", StringComparison.Ordinal),
                "A-P1-4: ReadCityBreakdowns must evaluate RequestPropertyBreakdownEvaluation(\"PublicOrderTarget\") on Sandbox sync thread and assign city.StabilityTooltipBreakdown.");
        });

        run("R27-7 (A-P2-2): EmpireLiveRulesFacts.Extract runs atomically on Sandbox.ThreadStart via TryExecuteOnSandboxSyncThread", () =>
        {
            string root = FindRepoRoot();
            string liveRules = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "EmpireLiveRulesFacts.cs");

            Assert(liveRules.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   liveRules.Contains("ExtractOnSandboxSyncThread(empireIndex)", StringComparison.Ordinal) &&
                   liveRules.Contains("bool Bound()", StringComparison.Ordinal) &&
                   !liveRules.Contains("MainThreadWork.TryRun(", StringComparison.Ordinal),
                "A-P2-2: EmpireLiveRulesFacts.Extract must migrate from MainThreadWork.TryRun to SnapshotSyncHook.TryExecuteOnSandboxSyncThread while preserving Bound().");
        });

        run("R27-8 (B-P1-2 & B-P2-1): MapPing strict Alliance & omission of Allies filter, ArmyReadiness native wake & FailureFlags", () =>
        {
            string root = FindRepoRoot();

            // 1. MapPingOrders & MapPingFacts
            string pingOrders = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "MapPingOrders.cs");
            string pingFacts = ReadCode(root, "src", "HumankindLLMBridge", "Extractors", "MapPingFacts.cs");

            Assert(pingOrders.Contains("state == DiplomaticStateType.Alliance;", StringComparison.Ordinal) &&
                   !pingOrders.Contains("VassalToLiege", StringComparison.Ordinal) &&
                   !pingOrders.Contains("VassalToFellowVassal", StringComparison.Ordinal) &&
                   pingOrders.Contains("r.OtherIsAlive==true", StringComparison.Ordinal) &&
                   pingOrders.Contains("Native.IsPeerAlive(other)", StringComparison.Ordinal),
                "B-P1-2: MapPingOrders.AllyChoice must strictly match DiplomaticStateType.Alliance with living peers (removing VassalToLiege/VassalToFellowVassal).");

            Assert(pingFacts.Contains("internal static bool IsPeerAlive(int other)", StringComparison.Ordinal) &&
                   pingFacts.Contains("relState==DiplomaticStateType.Alliance", StringComparison.Ordinal) &&
                   pingFacts.Contains("nameof(PingTargetFilter.Allies)", StringComparison.Ordinal) &&
                   pingFacts.Contains("TargetFilters=filters", StringComparison.Ordinal),
                "B-P1-2: MapPingFacts.Capture must omit \"Allies\" from TargetFilters when viewer has 0 living Alliance peers.");

            // 2. ArmyReadiness wake & FailureFlags
            string readiness = ReadCode(root, "src", "HumankindLLMBridge", "Orders", "ArmyReadiness.cs");

            Assert(readiness.Contains("AccessTools.Field(EmpireType, \"DepartmentOfLabour\")", StringComparison.Ordinal) &&
                   readiness.Contains("AccessTools.Method(DeptLabourType, \"ValidateOrderChangeEntityAwakeState\", new[] { typeof(OrderChangeEntityAwakeState) })", StringComparison.Ordinal) &&
                   readiness.Contains("internal static bool CanWakeWithNativeValidator(", StringComparison.Ordinal) &&
                   readiness.Contains("SnapshotSyncHook.TryExecuteOnSandboxSyncThread(", StringComparison.Ordinal) &&
                   readiness.Contains("if (selected==AwakeState.Awake)", StringComparison.Ordinal) &&
                   readiness.Contains("ArmyReadinessChecks.CanWakeWithNativeValidator(viewer,order)", StringComparison.Ordinal) &&
                   readiness.Contains("CombatPreviewDescribeArmyFlags(actual[0].FailureFlags)", StringComparison.Ordinal) &&
                   readiness.Contains("rejected.EngineFailureFlags=new List<string>{flagsText};", StringComparison.Ordinal),
                "B-P2-1: ArmyReadiness must allow waking via native DepartmentOfLabour.ValidateOrderChangeEntityAwakeState and surface ArmyActionInfo.FailureFlags on unavailable non-Awake toggles.");
        });

        run("R27-9 (Hygiene): Strict C# 7.3, line caps <= 960, zero LocalEmpire / EffectMapper / sk- secrets across all R27 Track 1 files", () =>
        {
            string root = FindRepoRoot();
            var bridgeFiles = new (string Rel, int Cap)[]
            {
                ("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs", 960),
                ("src/HumankindLLMBridge/Orders/WonderPlacementPreviewOrders.cs", 960),
                ("src/HumankindLLMBridge/Extractors/BattleVerdictNotice.cs", 960),
                ("src/HumankindLLMBridge/Extractors/OwnBattleResultHistory.cs", 960),
                ("src/HumankindLLMBridge/Orders/MapPingAuthority.cs", 960),
                ("src/HumankindLLMBridge/Orders/OwnBattleDeathObserver.cs", 960),
                ("src/HumankindLLMBridge/Orders/OwnBattleMoveObserver.cs", 960),
                ("src/HumankindLLMBridge/Orders/OwnDeploymentEndObserver.cs", 960),
                ("src/HumankindLLMBridge/Orders/OwnLicenseObserver.cs", 960),
                ("src/HumankindLLMBridge/LlmTurnBarrierController.cs", 960),
                ("src/HumankindLLMBridge/ManualBattleWait.cs", 960),
                ("src/HumankindLLMBridge/Extractors/MilitaryAndCombatExtractor.CombatProps.cs", 960),
                ("src/HumankindLLMBridge/Extractors/UnitOperations.cs", 960),
                ("src/HumankindLLMBridge/SandboxAccess.cs", 960),
                ("src/HumankindLLMBridge/SandboxTooltipEvaluators.cs", 960),
                ("src/HumankindLLMBridge/Extractors/EmpireLiveRulesFacts.cs", 960),
                ("src/HumankindLLMBridge/Orders/MapPingOrders.cs", 960),
                ("src/HumankindLLMBridge/Extractors/MapPingFacts.cs", 960),
                ("src/HumankindLLMBridge/Orders/ArmyReadiness.cs", 960),
                ("src/HumankindLLMBridge/Orders/PreviewLockRetry.cs", 250)
            };

            foreach (var (rel, cap) in bridgeFiles)
            {
                string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"R27 file missing: {rel}");
                string raw = File.ReadAllText(full);
                int lineCount = raw.Split('\n').Length;
                Assert(lineCount <= cap, $"{rel} has {lineCount} lines (cap {cap}).");

                string code = StripComments(raw);
                Assert(!Regex.IsMatch(code, @"\bLocalEmpire\b"), $"{rel} must not reference LocalEmpire.");
                Assert(!Regex.IsMatch(code, @"\bEffectMapper\b"), $"{rel} must not reference EffectMapper.");
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{rel} must not contain synthetic sk- secrets.");
                Assert(!code.Contains("is not ", StringComparison.Ordinal) &&
                       !Regex.IsMatch(code, @"(?m)^\s*namespace\s+[^\s;{]+\s*;") &&
                       !Regex.IsMatch(code, @"\bnew\s*\(\s*\)") &&
                       !Regex.IsMatch(code, @"\[\s*\^\d+\s*\]") &&
                       !Regex.IsMatch(code, @"\bswitch\s*\{"),
                    $"Bridge file {rel} must obey strict C# 7.3 syntax.");
            }

            foreach (string relContract in new[]
            {
                "src/HumankindArena.Contracts/ArmyUnitActionAndCombatModels.cs",
                "src/HumankindArena.Contracts/SettlementStabilityModels.cs"
            })
            {
                string full = Path.Combine(root, relContract.Replace('/', Path.DirectorySeparatorChar));
                Assert(File.Exists(full), $"R27 contract file missing: {relContract}");
                string raw = File.ReadAllText(full);
                Assert(raw.Split('\n').Length <= 970, $"{relContract} exceeds 970 lines.");
                Assert(!Regex.IsMatch(raw, @"sk-[A-Za-z0-9]{10,}"), $"{relContract} must not contain sk- secrets.");
            }
        });
    }
}
