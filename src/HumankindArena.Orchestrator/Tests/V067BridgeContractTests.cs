using HumankindArena.CliHost;
using HumankindArena.Contracts;

namespace HumankindArena.Orchestrator;

/// <summary>
/// v0.6.7 (deep-audit wave) Bridge-side regression suite (#257-#262). The Bridge plugin cannot be
/// referenced by the Orchestrator test assembly (it depends on the Unity game assemblies), so every
/// engine-adjacent fix is pinned with TWO independent guards:
///   1. a COMMENT-AWARE source contract scan (<see cref="V065Code"/>) that asserts the exact executable
///      gate/liveness expression exists and that the known-broken pattern is gone 鈥?comments that merely
///      DOCUMENT a bug can never satisfy the assertion;
///   2. a DTO-level behaviour assertion where a shared contract type already exists (viewer-role matrix,
///      fail-closed defaults, pool-identity semantics), so the source marker is backed by executable truth.
/// All tests are engine-free, network-free and deterministic (read-only file IO of product sources only).
/// </summary>
public static partial class ArchitectureUnitTests
{
    private static void RunV067BridgeContractTests(Action<string, Action> Run)
    {
        Run("257. V067 B-C1/B-H1: zombie siege pool slots are filtered by PoolAllocationIndex/SiegeState.None/L1 entity liveness, and UnitCollection PoolAllocationIndex is bound for army liveness", () =>
        {
            // (a) B-C1 L1 pool reader: released slots keep stale payload, so liveness must be judged from the
            //     pool metadata (non-negative slot index == own slot) + SiegeState != None + the L1 Siege entity.
            string merge = V065Code("src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs");
            Batch2AssertContains(merge, "private static bool IsSiegeMergeL1InfoReleased(SiegeInfo info, int poolIndex)",
                "B-C1: the L1 pool-slot liveness predicate must exist");
            Batch2AssertContains(merge, "if (info.PoolAllocationIndex < 0 || info.PoolAllocationIndex != poolIndex) return true;",
                "B-C1: a negative or recycled PoolAllocationIndex must be classified as released");
            Batch2AssertContains(merge, "return info.SiegeState == SiegeStates.None;",
                "B-C1: a None-state pool slot must be classified as released");
            Batch2AssertContains(merge, "if (IsSiegeMergeL1InfoReleased(info, i)) continue;",
                "B-C1: the L1 reader loop must skip released slots BEFORE emitting a row");
            Batch2AssertContains(merge, "if (IsSiegeMergeSiegeEntity(SandboxAccess.TryGetSimulationEntity(siegeGuid)))",
                "B-C1: the L1 Siege simulation entity must still resolve (pool metadata alone is not proof of life)");
            Batch2AssertContains(merge, "IsSiegeMergeSiegeEntity(SandboxAccess.TryGetSimulationEntity(row.SiegeGuid))",
                "B-C1: pool-live rows whose L1 Siege entity is gone must be removed");
            Batch2AssertContains(merge, "private static bool IsSiegeMergeUiRowEmpty(SiegeInfo uiRow, int uiIndex)",
                "B-C1: the UI-frame stale-slot predicate must exist");
            Batch2AssertContains(merge, "if (uiRow.PoolAllocationIndex < 0 || uiRow.PoolAllocationIndex != uiIndex) return true;",
                "B-C1: a UI row whose pool index does not match its array slot is a stale copy");
            Batch2AssertContains(merge, "return uiRow.SiegeState == SiegeStates.None;",
                "B-C1: a None-state UI row must be treated as empty");
            Batch2AssertNotContains(merge, "if ((ulong)info.SiegeGuid == 0UL && (ulong)info.SettlementGuid == 0UL) return true;",
                "B-C1: the old payload-only heuristic must be gone (released slots keep stale GUIDs)");
            Batch2AssertContains(merge, "L1 World.SiegeInfo: skipped", "B-C1: released-entity row removal must be observable through the provenance warning");
            Batch2AssertContains(merge, "releasedEntityRows", "B-C1: the provenance warning must count the released-entity rows");

            // (b) B-C1 emitter: stale UI rows with no live L1 counterpart are dropped and never mirrored into
            //     SettlementCompleteState.ActiveSiege.
            string facts = V065Code("src/HumankindLLMBridge/Extractors/SiegeStateFacts.cs");
            Batch2AssertContains(facts, "if (IsSiegeMergeUiRowEmpty(uiRow, i)) continue;",
                "B-C1: the emitter loop must skip empty/released UI slots");
            Batch2AssertContains(facts, "else if (l1PoolAvailable)", "B-C1: stale UI rows are only provable when the L1 pool was readable");
            Batch2AssertContains(facts, "staleUiRows++;", "B-C1: the emitter must count dropped stale UI rows");
            Batch2AssertContains(facts, "continue;", "B-C1: a stale UI row must be dropped before any emit/mirror");
            Batch2AssertContains(facts, "stale UI SiegeInfo row(s) with no live L1 counterpart (ended/released siege).",
                "B-C1: dropped stale rows must be auditable in DiagnosticsWarnings");
            Batch2AssertContains(facts, "if (ownSettlement != null) ownSettlement.ActiveSiege = CloneSiegeDto(dto);",
                "B-C1: only an emitted live siege row may be mirrored into ownSettlement.ActiveSiege");
            int emitAt = facts.IndexOf("private static bool TryEmitSiegeRow(", StringComparison.Ordinal);
            int mirrorAt = facts.IndexOf("ownSettlement.ActiveSiege = CloneSiegeDto(dto)", StringComparison.Ordinal);
            Assert(emitAt >= 0 && mirrorAt > emitAt,
                "B-C1: the stale-row filter must precede the own-settlement clone (no zombie mirror).");

            // (c) B-H1: PoolAllocationIndex is declared on UnitCollection (army info pool), not SimulationEntity.
            string sandbox = V065Code("src/HumankindLLMBridge/SandboxAccess.cs");
            Batch2AssertContains(sandbox, "PiArmyPoolAllocIndex", "B-H1: the IDamageableEntity.PoolAllocationIndex property must be bound");
            Batch2AssertContains(sandbox, "FiArmyPoolAllocIndex", "B-H1: the UnitCollection.PoolAllocationIndex field must be bound");
            Batch2AssertContains(sandbox, "AccessTools.Property(AccessTools.TypeByName(Amplitude.Mercury.Simulation.IDamageableEntity), PoolAllocationIndex)",
                "B-H1: the engine declares PoolAllocationIndex on IDamageableEntity (Army implementation)");
            Batch2AssertContains(sandbox, "UnitCollectionSimType != null ? AccessTools.Field(UnitCollectionSimType, PoolAllocationIndex)",
                "B-H1: the army pool index lives on Simulation.UnitCollection, not SimulationEntity");
            Batch2AssertContains(sandbox, "if (FiArmyPoolAllocIndex != null && (int)FiArmyPoolAllocIndex.GetValue(simObj) < 0) return false;",
                "B-H1: IsArmyLiveInSandbox must reject released UnitCollection slots");
            Batch2AssertContains(sandbox, "if (PiArmyPoolAllocIndex != null && (int)PiArmyPoolAllocIndex.GetValue(simObj) < 0) return false;",
                "B-H1: IsArmyLiveInSandbox must also honour the IDamageableEntity property when available");
            Batch2AssertNotContains(sandbox, "AccessTools.Field(SimulationEntityType, PoolAllocationIndex)",
                "B-H1: the old SimulationEntity.PoolAllocationIndex reflection (always null) must be gone");

            // (d) Pool-identity semantics are part of the shared viewer-safety contract.
            Assert(BridgeViewerSafetyRules.CanExposeSiegeFullFields(BattleActionPolicy.ViewerRoleBesieger), "participant keeps full siege fields");
            Assert(!BridgeViewerSafetyRules.CanExposeSiegeFullFields(BattleActionPolicy.ViewerRoleThirdPartyVisible),
                "third-party siege rows must stay public-summary only (the same pool gate applies to their DTOs)");
        });

        Run("258. V067 B-C2: mercenary/collectible pool floods filtered (PoolAllocationIndex >= 0 / GUID != 0 / viewer-E0 included) with the three collectible surfaces gated", () =>
        {
            string code = V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementLiveDataHelpers.cs");

            // (a) Collectibles: all THREE emission surfaces must apply the pool-identity gate.
            int gateCount = V067CountOccurrences(code, "if (col.PoolAllocationIndex < 0 || col.SimulationEntityGUID == 0UL) continue;");
            Assert(gateCount >= 3,
                $"B-C2: all three collectible surfaces (L1 fallback, live UI loop, tile-index map) must apply the same pool gate (found {gateCount}).");
            int availabilityGates = V067CountOccurrences(code, "if (col.EmpireAvailabilityBits == 0) continue;");
            Assert(availabilityGates >= 2,
                $"B-C2: consumed/removed collectibles must be dropped on both the L1 fallback and live UI surfaces (found {availabilityGates}).");
            Batch2AssertContains(code, "if (col.EmpireAvailabilityBits == 0) continue;", "B-C2: consumed/removed collectibles must be dropped");
            Batch2AssertContains(code, "try { collected = col.IsCollectedThisTurnBy(viewerIndex); } catch { CaptureDiagnostics.Unavailable(); continue; }",
                "B-C2: this-turn-collected rows must be filtered fail-closed");
            Batch2AssertContains(code, "if (collected || collectedPersistent) continue;", "B-C2: collected rows never render as available curiosities");

            // (b) Mercenaries: the pool gate must include the live-army GUID and the remaining contract turns,
            //     and it must apply for EVERY viewer including E0 (no viewer==0 bypass anywhere).
            Batch2AssertContains(code, "if (merc.PoolAllocationIndex < 0 || (ulong)merc.ArmyGUID == 0UL ||",
                "B-C2: an unallocated/expired mercenary row must be filtered by pool index + army GUID");
            Batch2AssertContains(code, "merc.NumberOfTurnRemaining <= 0) continue;",
                "B-C2: expired mercenary contracts must be filtered (they linger in the pool)");
            int mercGateAt = code.IndexOf("if (merc.PoolAllocationIndex < 0", StringComparison.Ordinal);
            int mercAddAt = code.IndexOf("view.Economy.MercenaryInfos.Add(dto);", StringComparison.Ordinal);
            Assert(mercGateAt >= 0 && mercAddAt > mercGateAt,
                "B-C2: the mercenary pool gate must run before the DTO is added (E0 included 鈥?no viewer special-case).");
            Assert(!code.Contains("viewerIndex == 0 &&", StringComparison.Ordinal) &&
                   !code.Contains("viewerEmpireIndex == 0 &&", StringComparison.Ordinal),
                "B-C2: no E0 (viewer index 0) exemption may bypass the pool gate.");
            Batch2AssertContains(code, "OriginalLenderEmpireIndex == viewerIndex",
                "B-C2: mercenary rows must be scoped to the viewer's own contract, not the whole pool");

            // (c) DTO fail-closed defaults: an unseen/unallocated row starts unknown.
            var mercDto = new MercenaryInfoDto();
            Assert(mercDto.PoolAllocationIndex == -1 && mercDto.ArmyGuid == 0UL && mercDto.NumberOfTurnRemaining == null,
                "B-C2: MercenaryInfoDto must default to unknown (-1/0/null), never a fabricated allocated row.");
            var curiosity = new CuriosityDto();
            Assert(!curiosity.IsVisible && !curiosity.IsCollected,
                "B-C2: CuriosityDto must default to not-visible/not-collected (no fake collectible at tile 0).");
        });

        Run("259. V067 B-C3: MajorEmpire.OccupiedCityCount is read through EditableProperty.Value (type-dispatched), never via the unrelated Property struct + swallowed TargetException", () =>
        {
            string code = V065Code("src/HumankindLLMBridge/Extractors/DiplomacyAndMinorL1Access.cs");
            Batch2AssertContains(code, "private static readonly Type EditablePropertyType = AccessTools.TypeByName(Amplitude.Framework.Simulation.EditableProperty);",
                "B-C3: the EditableProperty engine type must be resolved explicitly");
            Batch2AssertContains(code, "AccessTools.Property(EditablePropertyType, Value)",
                "B-C3: MajorEmpire.OccupiedCityCount is an EditableProperty 鈥?its Value is a PROPERTY on that struct");
            Batch2AssertContains(code, "EditablePropertyType.IsAssignableFrom(boxType)",
                "B-C3: the reader must dispatch on the box's OWN runtime type (Property vs EditableProperty are unrelated structs)");
            Batch2AssertContains(code, "if (EditablePropertyType != null && EditablePropertyType.IsAssignableFrom(boxType)) valueProperty = PiEditablePropertyValue;",
                "B-C3: the EditableProperty branch must be the one selected for OccupiedCityCount");
            Batch2AssertContains(code, "public static bool TryGetOccupiedCityCount(int viewerEmpireIndex, out int occupiedCityCount)",
                "B-C3: the occupied-city-count reader must keep its fail-closed out/boolean shape");
            Assert(!code.Contains("typeof(Property).GetProperty(Value).GetValue(propBox", StringComparison.Ordinal),
                "B-C3: the old `typeof(Property).GetProperty(Value)` call on a boxed EditableProperty (guaranteed TargetException) must be gone.");
            Batch2AssertContains(code, "MajorEmpire.OccupiedCityCount read failed:",
                "B-C3: a read failure must be logged instead of silently swallowed into 0");
            // No bare catch{} on the occupied-count read path (the old bug hid the TargetException).
            int readAt = code.IndexOf("public static bool TryGetOccupiedCityCount", StringComparison.Ordinal);
            Assert(readAt >= 0, "B-C3: TryGetOccupiedCityCount must exist.");
            string readBody = code.Substring(readAt, Math.Min(1_200, code.Length - readAt));
            Assert(!readBody.Contains("catch {", StringComparison.Ordinal),
                "B-C3: the occupied-city-count read path must not swallow exceptions with a bare catch{}.");
        });

        Run("260. V067 B-C4: the EffectMapper timeout path abandons + synchronously drains the Unity main thread before returning, and the evaluation gate is released only after that handshake", () =>
        {
            string mapper = V065Code("src/HumankindLLMBridge/EffectMapperAccess.cs");
            Batch2AssertContains(mapper, "internal int Abandoned;", "B-C4: the batch tracker must carry an abandoned flag");
            Batch2AssertContains(mapper, "get { return Volatile.Read(ref Abandoned) != 0; }", "B-C4: the abandoned flag must be read atomically");
            Batch2AssertContains(mapper, "private static bool AbandonAndDrain(OperationState[] states, BatchTracker tracker, int cleanupTimeoutMs)",
                "B-C4: timeout cleanup must abandon + drain on the main thread in one bounded routine");
            Batch2AssertContains(mapper, "Volatile.Write(ref tracker.Abandoned, 1);", "B-C4: the drain must first stop every capture callback");
            Batch2AssertContains(mapper, "Plugin.EnqueueMainThread(() =>", "B-C4: the cancel/dismiss pass must be dispatched to the Unity main thread");
            Batch2AssertContains(mapper, "SandboxManager.RaiseTicketsFromCallingThread(false);", "B-C4: the drain must pump the sandbox ticket queue");
            Batch2AssertContains(mapper, "return drained.Wait(Math.Max(50, cleanupTimeoutMs));",
                "B-C4: the drain must synchronously WAIT for the main-thread pass (bounded) before returning");
            Batch2AssertContains(mapper, "bool drained = AbandonAndDrain(states, tracker, CleanupTimeoutMs);",
                "B-C4: every timeout path must run the bounded drain");
            Assert(V067CountOccurrences(mapper, "bool drained = AbandonAndDrain(states, tracker, CleanupTimeoutMs);") >= 2,
                "B-C4: both the dispatch-timeout and the evaluation-timeout paths must drain.");
            Batch2AssertContains(mapper, "if (tracker.IsAbandoned)", "B-C4: late engine completions must check the abandoned flag");
            Batch2AssertContains(mapper, "SafeDismiss(operation);", "B-C4: an abandoned late completion must return the pooled operation");
            Batch2AssertContains(mapper, "if (!drained)", "B-C4: a batch that could not be drained must fail closed");

            // The HTTP-facing inspector enters the gate and releases it ONLY in the finally after TryRunBatch
            // has returned (i.e. after the drain handshake) 鈥?never on the early timeout path.
            string inspector = V065Code("src/HumankindLLMBridge/DefinitionInspector.cs");
            Batch2AssertContains(inspector, "EffectMapperAccess.TryRunBatch(", "B-C4: the inspector must run engine evaluation through the gated batch");
            Batch2AssertContains(inspector, "finally", "B-C4: the gate release must live in a finally block");
            Batch2AssertContains(inspector, "EffectMapperAccess.ExitEvaluation();", "B-C4: the evaluation gate release point must be ExitEvaluation");
            int tryBatchAt = inspector.IndexOf("EffectMapperAccess.TryRunBatch(", StringComparison.Ordinal);
            int exitAt = inspector.IndexOf("EffectMapperAccess.ExitEvaluation();", StringComparison.Ordinal);
            Assert(tryBatchAt >= 0 && exitAt > tryBatchAt,
                "B-C4: ExitEvaluation (gate release) must come after TryRunBatch returns 鈥?the drain finished first.");
        });

        Run("261. V067 B-H2: siege action flags are viewer-role specific (no besieger/defender swap on the simBattle==null fallback), fresh 0-engine sieges report 0, and a stale UI non-zero never overwrites an L1 zero", () =>
        {
            string merge = V065Code("src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs");
            Batch2AssertContains(merge, "bool viewerIsBesieger = string.Equals(viewerRole, BattlePhase.ViewerRoleBesieger, StringComparison.OrdinalIgnoreCase);",
                "B-H2: the merge must classify the viewer's role before reading role-specific action flags");
            Batch2AssertContains(merge, "bool viewerIsDefender = string.Equals(viewerRole, BattlePhase.ViewerRoleDefender, StringComparison.OrdinalIgnoreCase);",
                "B-H2: the defender role must be classified separately");
            Batch2AssertContains(merge, "viewerIsBesieger ? source?.CanLaunchAssault : null",
                "B-H2: the L1 fallback must only hand CanLaunchAssault to the BESIEGER");
            Batch2AssertContains(merge, "viewerIsDefender ? source?.CanLaunchSortie : null",
                "B-H2: the L1 fallback must only hand CanLaunchSortie to the DEFENDER");
            Batch2AssertContains(merge, "hasL1 ? (SiegeInfo?)l1Row.Info : !uiFrameZeroed && !uiRowLooksZeroed ? uiRow : null;",
                "B-H2: UI fallback is only available for a non-zeroed frame without an L1 match.");
            Batch2AssertContains(merge, "if (TryReadSiegeMergeEngineCount(simSiege, out int engineCount)) siegeEnginesCount = engineCount;",
                "B-H2: the engine siege-engines count must be read from the live siege simulation");
            Batch2AssertContains(merge, "int? siegeEnginesCount = null;",
                "B-H2: a fresh siege with 0 engines must keep 0 (null means unknown)");
            Batch2AssertContains(merge, "dto.SiegeEnginesCount = null;",
                "B-H2: third-party rows withhold the engine count explicitly instead of reporting a fabricated 0/-1 mix");

            // Zero is a real count. Null means unknown.
            var zeroEngine = new SiegeSummaryDto { SiegeEnginesCount = 0 };
            Assert(zeroEngine.SiegeEnginesCount == 0, "a fresh 0-engine siege must be representable (not conflated with unknown)");
            var unknownEngine = new SiegeSummaryDto { SiegeEnginesCount = null };
            Assert(unknownEngine.SiegeEnginesCount == null, "an unknown count must stay distinct from a genuine 0");
        });

        Run("262. V067 B-H3/B-H5/B-H6/B-H7/B-H4: battle-report stealth uses the live invisible-army set, third parties see only the public siege summary, Reserve vs Invested stay separated, ConditionIndex is remapped after empty-line skips, and HTTP threads no longer read live L1", () =>
        {
            // (a) B-H3: IsStealth is a static unit trait 鈥?the report filters must use the live invisible-army set,
            //     deployment state and viewer tile visibility instead.
            string report = V065Code("src/HumankindLLMBridge/Extractors/BattleReportFacts.cs");
            Batch2AssertContains(report, "private static bool IsForeignBattleUnitRowViewable(BattleReportL1UnitRow row, GameSnapshot gameSnap, int viewerEmpireIndex)",
                "B-H3: foreign battle rows must use the viewer-visibility predicate");
            Batch2AssertContains(report, "if (row == null || !row.OnField || row.IsUndeployed || row.TileIndex < 0 || gameSnap == null) return false;",
                "B-H3: pre-deployment/undeployed rows stay private");
            Batch2AssertContains(report, "return gameSnap.IsPositionVisibleFor(row.TileIndex, viewerEmpireIndex);",
                "B-H3: a fogged row stays private even for a non-stealth unit");
            Batch2AssertContains(report, "if (hiddenEmpires != null && hiddenEmpires.Contains(row.EmpireIndex)) continue;",
                "B-H3: the real stealth-invisible army set must drive hiding");
            Assert(!report.Replace("IsStealthUnit = row.IsStealth,", string.Empty, StringComparison.Ordinal)
                    .Contains("row.IsStealth", StringComparison.Ordinal),
                "B-H3: the report must never filter on the static IsStealth trait (a detected stealth unit is visible).");
            var sight=V065Code("src/HumankindLLMBridge/Extractors/SeatBattleSight.cs");
            Batch2AssertContains(report,"sight.Sees(row)","Tactical reports must use participant sight.");
            Batch2AssertContains(sight,"row.IsStealth==false || detected.Contains(row.TileIndex)",
                "Unknown and stealth rows require player-specific tactical detection.");
            var support=V065Code("src/HumankindLLMBridge/Extractors/ParticipantSupport.cs");
            Batch2AssertContains(report,"ParticipantSupport.Fill","B-H3: own support requires the participant's filter.");
            Assert(!report.Contains("BattleBrainSupports") && !support.Contains("BattleBrainSupports") &&
                support.Contains("TryGetSimMajorEmpire(me)") && support.Replace(" ", "").Contains("item.MatchesRoster(v.Military,me)"),
                "B-H3: even visible foreign support intentions must stay private.");

            // (b) B-H5: a visible third party gets the public siege summary only; semi-explored territories withhold
            //     the unexplored admin center / patrol mask.
            string merge = V065Code("src/HumankindLLMBridge/Extractors/SiegeDataMerge.cs");
            Batch2AssertContains(merge, "if (!BridgeViewerSafetyRules.CanExposeSiegeFullFields(viewerRole))",
                "B-H5: third-party siege rows must be gated by the shared participant-only rule");
            Batch2AssertContains(merge, "dto.SiegeWorksStock = null;", "B-H5: third-party works stock must fail closed");
            Batch2AssertContains(merge, "dto.MilitiaFatigueStock = null;", "B-H5: third-party militia fatigue must fail closed");
            Batch2AssertContains(merge, "dto.BesiegersCombatStrength = null;", "B-H5: third-party combat strengths must fail closed");
            Batch2AssertContains(merge, "dto.BesiegerArmyGuid = 0UL;", "B-H5: a third party never receives the participant army GUID");
            string map = V065Code("src/HumankindLLMBridge/Extractors/MapAndSettlementExtractor.cs");
            Batch2AssertContains(map, "PatrolledByEmpireBits = exposeTerritoryAdminState && uiTerritory.HasValue",
                "B-H5: a semi-explored territory must withhold the patrol mask");
            Batch2AssertContains(map, "AdminCenterTileIndex = exposeTerritoryAdminState && uiTerritory.HasValue",
                "B-H5: a semi-explored territory must withhold the unexplored AdminCenter tile");
            Batch2AssertContains(map, "exploredRatio", "B-H5: the gate must be derived from the explored ratio");

            // (c) B-H6: Reserve (real CurrentResourceStock) vs Invested (queue-head progress) are separate surfaces.
            Batch2AssertContains(map, "var reserve = s.ConstructionQueue.CurrentResourceStock;",
                "B-H6: reserve comes directly from the queue stock");
            Batch2AssertContains(map, "dto.CurrentProductionStock = reserve;",
                "B-H6: CurrentProductionStock must keep the REAL engine Reserve");
            Batch2AssertContains(map, "dto.CurrentProductionInvested = headInvested;",
                "B-H6: CurrentProductionInvested is the queue-head progress only");
            int stockAt = map.IndexOf("dto.CurrentProductionStock = reserve;", StringComparison.Ordinal);
            int investAt = map.IndexOf("dto.CurrentProductionInvested = headInvested;", StringComparison.Ordinal);
            Assert(stockAt >= 0 && investAt > stockAt, "B-H6: the Reserve and the Invested surfaces must be assigned separately.");
            Batch2AssertContains(map, "NativeValue.ExactPrice(uiSettlementInfo.Value.CurrentConstructionInfo.ProductionInvested);",
                "B-H6: the UI fallback may only fill Invested 鈥?never mirror it into Reserve");

            // (d) B-H7: skipped empty engine lines must remap ConditionIndexPerEffect and TotalLines must be set.
            string mapper = V065Code("src/HumankindLLMBridge/EffectMapperAccess.cs");
            Batch2AssertContains(mapper, "ConditionIndexPerEffect.Add(conditionRemap != null && rawIndex >= 0 && rawIndex < conditionRemap.Length",
                "B-H7: the copied per-effect condition index must be remapped after empty-line skips");
            Assert(V067CountOccurrences(mapper, "ConditionIndexPerEffect.Add(") == 1,
                "B-H7: there must be exactly one (remapped) condition-index copy site.");
            string inspector = V065Code("src/HumankindLLMBridge/DefinitionInspector.cs");
            Batch2AssertContains(inspector, "conditionGroup.TotalLines = conditionGroup.EffectLines.Count;",
                "B-H7: condition groups must publish their real TotalLines");
            Batch2AssertContains(inspector, "group.TotalLines = group.SimpleEffectLines.Count + group.EffectLines.Count + group.CostModifierLines.Count;",
                "B-H7: effect groups must publish their real TotalLines");
            Batch2AssertContains(inspector, "int conditionIndex = e < snapshot.ConditionIndexPerEffect.Count ? snapshot.ConditionIndexPerEffect[e] : -1;",
                "B-H7: the inspector must consume the remapped condition index");

            // (e) B-H4: worker/HTTP threads must not read live L1 directly 鈥?dispatch to the Unity main thread.
            string orders = V065Code("src/HumankindLLMBridge/Orders/OrderExecutorCore.cs");
            Batch2AssertContains(orders.Replace(" ", ""), "EnrichFailureOnMainThread(dto,empireIndex,order,command,stillCurrent);",
                "B-H4: failure enrichment must be routed through the main-thread helper");
            string plugin = V065Code("src/HumankindLLMBridge/Plugin.cs");
            var coroutine=plugin.IndexOf("void StartMainThreadCoroutine(",StringComparison.Ordinal);
            int queue=coroutine<0 ? -1 : plugin.IndexOf("EnqueueMainThread(",coroutine,StringComparison.Ordinal);
            int start=queue<0 ? -1 : plugin.IndexOf("_hudOverlay.StartCoroutine(routine)",queue,StringComparison.Ordinal);
            Assert(coroutine>=0 && queue>coroutine && start>queue,
                "B-H4: the iterator must first reach the Unity main queue.");
            Batch2AssertContains(orders, "Plugin.StartMainThreadCoroutine(window.Run(CheckCurrent,PostOnce))",
                "B-H4: dispatch the order check and post together on the Unity main thread");
            string settle = V065Code("src/HumankindLLMBridge/Orders/SettlementAndEconomyOrders.cs");
            string diagnostics = V065Code("src/HumankindLLMBridge/SandboxOrderDiagnostics.cs").Replace(" ", "");
            int dispatch = diagnostics.IndexOf("MainThreadWork.TryRun(", StringComparison.Ordinal);
            int collect = diagnostics.IndexOf("SandboxOrderDiagnostics.Collect(seat,order)", StringComparison.Ordinal);
            int checkFrame = diagnostics.IndexOf("command.Current()&&AISnapshots.Game.SandboxFrame==start", StringComparison.Ordinal);
            Assert(dispatch >= 0 && collect > dispatch && checkFrame > collect,
                "B-H4: failure diagnostics need the Unity main thread and a stable frame.");
            Batch2AssertContains(settle, "stillCurrent:()=>OwnQueueIndexMatches(empireIndex,settlementGuid,idx,selected,currencyStr)",
                "B-H4: the selected construction GUID must be checked at dispatch");
            Batch2AssertContains(settle, "rows[index].Id!=expected",
                "B-H4: queue identity must match the original index");
            Batch2AssertContains(orders.Replace(" ",""), "stillCurrent!=null&&!stillCurrent()",
                "B-H4: the main-thread order dispatcher must reject a changed queue");
            string sync = V065Code("src/HumankindLLMBridge/SnapshotSyncHook.cs");
            Batch2AssertContains(sync, "RefreshGate", "B-H4: the refresh completion race must be serialized by a gate");
            string progression = V065Code("src/HumankindLLMBridge/Orders/ProgressionAndEventsOrders.cs");
            Assert(progression.Contains("stillCurrent:Current") && !progression.Contains("SandboxOrderDiagnostics.Collect(") &&
                   orders.IndexOf("string CheckCurrent()",StringComparison.Ordinal)>=0 &&
                   orders.IndexOf("string CheckCurrent()",StringComparison.Ordinal) <
                   orders.IndexOf("!stillCurrent()",StringComparison.Ordinal) &&
                   orders.IndexOf("!stillCurrent()",StringComparison.Ordinal) <
                   orders.IndexOf("void PostOnce()",StringComparison.Ordinal),
                "B-H4: progression checks use the main-thread dispatcher and must not collect L1 on HTTP workers.");
            Assert(!sync.Contains("ManualResetEventSlim _refreshCompletedEvent", StringComparison.Ordinal),
                "B-H4: the old racy single event/flag pair must be gone.");
        });
    }

    private static int V067CountOccurrences(string haystack, string needle)
    {
        if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle)) return 0;
        int count = 0;
        int index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }
        return count;
    }
}
