using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using Amplitude;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.AI;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using Math = System.Math;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using UIGameData = Amplitude.Mercury.Interop.GameSnapshot.Data;

namespace HumankindLLMBridge
{
    internal static partial class LateWarTelemetryExtractor
    {

        private static readonly Type MajorEmpireSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type SettlementSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type SimRelationType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticRelation");
        private static readonly Type SimAmbassyType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAmbassy");

        private static readonly FieldInfo FiMajorAgentHardCap = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "AgentHardCap") : null;
        private static readonly FieldInfo FiMajorAgentCounting = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "AgentCountingTowardHardCap") : null;
        private static readonly FieldInfo FiMajorOverallQueuedAgent = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "OverallQueuedAgent") : null;
        private static readonly FieldInfo FiMajorStealthDetectGlobal = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "StealthDetectionGlobalBonus") : null;
        private static readonly FieldInfo FiMajorBonusSciIntel = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "BonusSciencePerIntelCollect") : null;
        private static readonly FieldInfo FiMajorBonusInfIntel = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "BonusInfluencePerIntelCollect") : null;
        private static readonly FieldInfo FiMajorBonusLevBattle = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "BonusLeveragePerBattleWinWithoutLoss") : null;
        private static readonly FieldInfo FiMajorLevCostMult = MajorEmpireSimType != null ? AccessTools.Field(MajorEmpireSimType, "LeverageActionCostMultiplier") : null;

        private static readonly FieldInfo FiSettlementPoolIndex = SettlementSimType != null ? AccessTools.Field(SettlementSimType, "PoolAllocationIndex") : null;
        private static readonly FieldInfo FiSettlementEmpireRef = SettlementSimType != null ? AccessTools.Field(SettlementSimType, "Empire") : null;
        private static readonly PropertyInfo PiSettlementEmpireEntity = FiSettlementEmpireRef != null
            ? FiSettlementEmpireRef.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly FieldInfo FiSettlementMilitiaSizeMult = SettlementSimType != null ? AccessTools.Field(SettlementSimType, "MilitiaSizeMultiplier") : null;
        private static readonly FieldInfo FiSettlementMilitiaVetLevel = SettlementSimType != null ? AccessTools.Field(SettlementSimType, "MilitiaVeterancyLevel") : null;
        private static readonly FieldInfo FiSettlementStealthDetectBonus = SettlementSimType != null ? AccessTools.Field(SettlementSimType, "StealthDetectionFactorBonus") : null;

        private static readonly Func<object, int> FastReadSettlementPoolIndex = CompileFieldGetter<int>(FiSettlementPoolIndex);
        private static readonly Func<object, FixedPoint> FastReadSettMilitiaSizeMult = CompileFixedPointGetter(FiSettlementMilitiaSizeMult);
        private static readonly Func<object, FixedPoint> FastReadSettMilitiaVetLevel = CompileFixedPointGetter(FiSettlementMilitiaVetLevel);
        private static readonly Func<object, FixedPoint> FastReadSettStealthDetectBonus = CompileFixedPointGetter(FiSettlementStealthDetectBonus);

        private static readonly FieldInfo FiRelationLeftEmpireIndex = SimRelationType != null ? AccessTools.Field(SimRelationType, "LeftEmpireIndex") : null;
        private static readonly FieldInfo FiRelationRightEmpireIndex = SimRelationType != null ? AccessTools.Field(SimRelationType, "RightEmpireIndex") : null;
        private static readonly FieldInfo FiRelationLogEntries = SimRelationType != null ? AccessTools.Field(SimRelationType, "LogEntries") : null;

        private static readonly FieldInfo FiAmbassyMyEmpireRef = SimAmbassyType != null ? AccessTools.Field(SimAmbassyType, "MyEmpire") : null;
        private static readonly FieldInfo FiAmbassyOtherEmpireRef = SimAmbassyType != null ? AccessTools.Field(SimAmbassyType, "OtherEmpire") : null;
        private static readonly PropertyInfo PiAmbassyMyEmpireEntity = FiAmbassyMyEmpireRef != null
            ? FiAmbassyMyEmpireRef.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;
        private static readonly PropertyInfo PiAmbassyOtherEmpireEntity = FiAmbassyOtherEmpireRef != null
            ? FiAmbassyOtherEmpireRef.FieldType.GetProperty("Entity", BindingFlags.Public | BindingFlags.Instance)
            : null;

        private static readonly FieldInfo FiAmbassyTimeoutEndTurn = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "TurnNumberAtWhichTimeoutEnds")
            : null;
        private static readonly FieldInfo FiAmbassyAllOutWarTurnsAtZeroWs = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "AllOutWarNumberOfTurnLoserAt0WarSupportAndForceSurrenderAvailable")
            : null;
        private static readonly FieldInfo FiAmbassyAllOutWarWhitePeaceRefused = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "AllOutWarNumberOfWhitePeaceRefused")
            : null;
        private static readonly FieldInfo FiAmbassyAllOutWarSurrenderRefused = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "AllOutWarNumberOfSurrenderProposalRefused")
            : null;
        private static readonly FieldInfo FiAmbassyAllOutWarTurnsWithoutMoral = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "AllOutWarNumberOfTurnWithoutMoral")
            : null;
        private static readonly FieldInfo FiAmbassyAllOutWarOtherTurnsWithoutMoral = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "AllOutWarNumberOfTurnOtherWithoutMoral")
            : null;
        private static readonly FieldInfo FiAmbassyAllOutWarMoralPenalty = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "AllOutWarMoralPenalty")
            : null;
        private static readonly FieldInfo FiAmbassyAllOutWarStabilityPenaltyMult = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "AllOutWarStabilityPenaltyMultiplier")
            : null;
        private static readonly FieldInfo FiAmbassyWarScoreGlobalMult = SimAmbassyType != null
            ? AccessTools.Field(SimAmbassyType, "WarScoreGlobalMultiplier")
            : null;

        private static HashSet<int> BuildKnownMinors(int viewerIndex, AIEmpire me, AIGameSnapshot gameSnap)
        {
            var known = new HashSet<int>();
            if (me == null || gameSnap?.MinorEmpires == null || viewerIndex < 0) return known;
            int majorCount = gameSnap.MajorEmpires != null ? gameSnap.MajorEmpires.Length : 0;
            for (int i = 0; i < gameSnap.MinorEmpires.Length; i++)
            {
                var minor = gameSnap.MinorEmpires[i];
                if (minor != null && minor.IsAlive && minor.EmpireIndex >= majorCount &&
                    (minor.MajorEmpireMet & me.EmpireBits) != 0 &&
                    minor.RelationPerMajorEmpire != null &&
                    viewerIndex < minor.RelationPerMajorEmpire.Length)
                    known.Add(minor.EmpireIndex);
            }
            return known;
        }

        private static List<SettlementSurveillanceDto> ExtractOwnSettlementSurveillance(
            int viewerIndex,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            UIGameData uiGameData,
            EntityMaps maps)
        {
            HashSet<int> knownMinors = BuildKnownMinors(viewerIndex, me, gameSnap);
            // R6-B1: Read synchronous L1 Sandbox.World.SettlementInfo and
            // Sandbox.MinorFactionManager.SettlementCrisisAllocator directly; fall back to
            // PresentationData only when the corresponding L1 pool is unavailable.
            bool hasL1SettPool = WorldL1Pools.TryGetSettlementInfoPool(out var l1SettPool, out int l1SettCap);
            var uiSettPool = !hasL1SettPool && uiGameData != null
                ? uiGameData.SettlementInfo
                : default(ArrayWithFrame<SettlementInfo>);
            if (!hasL1SettPool && uiSettPool.Data == null) return null;

            bool hasL1CrisisPool = WorldL1Pools.TryGetSettlementCrisisPool(out var l1CrisisPool, out int l1CrisisCap);
            var uiCrisisPool = !hasL1CrisisPool && uiGameData != null
                ? uiGameData.SettlementCrisisInfo
                : default(ArrayWithFrame<SettlementCrisisInfo>);
            int uiCrisisLen = !hasL1CrisisPool && uiCrisisPool.Data != null
                ? Math.Min(uiCrisisPool.Length, uiCrisisPool.Data.Length)
                : 0;

            var results = new List<SettlementSurveillanceDto>();
            int count = hasL1SettPool ? l1SettCap : Math.Min(uiSettPool.Length, uiSettPool.Data.Length);

            for (int i = 0; i < count; i++)
            {
                var si = hasL1SettPool ? l1SettPool[i] : uiSettPool[i];
                if (si.PoolAllocationIndex != i || si.SimulationEntityGUID == 0UL || si.EmpireIndex != viewerIndex)
                    continue;

                object simSett = LookupEntity(maps.Settlements, maps.Ready, si.SimulationEntityGUID);
                if (!VerifyOwnSettlementSlot(simSett, si.SimulationEntityGUID, i, viewerIndex))
                    continue;

                bool? crisisActive = si.IsInCrisis;
                int? turnsBeforeMigration = null;
                int? crisisMinorIndex = null;

                if (si.CrisisInfoIndex >= 0)
                {
                    bool hasCrisisRow = false;
                    var ci = default(SettlementCrisisInfo);
                    if (hasL1CrisisPool)
                    {
                        if (si.CrisisInfoIndex < l1CrisisCap)
                        {
                            ci = l1CrisisPool[si.CrisisInfoIndex];
                            hasCrisisRow = true;
                        }
                    }
                    else if (uiCrisisPool.Data != null && si.CrisisInfoIndex < uiCrisisLen)
                    {
                        ci = uiCrisisPool[si.CrisisInfoIndex];
                        hasCrisisRow = true;
                    }

                    if (hasCrisisRow &&
                        ci.PoolAllocationIndex == si.CrisisInfoIndex &&
                        (ulong)ci.SettlementGUID == si.SimulationEntityGUID)
                    {
                        crisisActive = ci.IsActive;
                        turnsBeforeMigration = NativeValue.FiniteTurns(ci.NumberOfTurnBeforeNextMigration);
                        crisisMinorIndex = ci.MinorEmpireIndex >= 0 && knownMinors != null && knownMinors.Contains(ci.MinorEmpireIndex)
                            ? (int?)ci.MinorEmpireIndex : null;
                    }
                }

                // OccupiedCityTerritoryCount is an Empire property. Reading it on
                // the settlement does not establish a per-settlement quantity.
                results.Add(new SettlementSurveillanceDto
                {
                    SettlementGuid = si.SimulationEntityGUID,
                    IsManipulated = si.IsManipulated,
                    // Native city pins test only the viewer bit on a foreign settlement.
                    CrisisActive = crisisActive,
                    CrisisTurnsBeforeNextMigration = turnsBeforeMigration,
                    CrisisMinorEmpireIndex = crisisMinorIndex,
                    MilitiaSizeMultiplierExact = ReadFastExact(simSett, FastReadSettMilitiaSizeMult, FiSettlementMilitiaSizeMult),
                    MilitiaVeterancyLevel = ReadFastExact(simSett, FastReadSettMilitiaVetLevel, FiSettlementMilitiaVetLevel),
                    StealthDetectionFactorBonusExact = ReadFastExact(simSett, FastReadSettStealthDetectBonus, FiSettlementStealthDetectBonus)
                });
            }

            return results;
        }

        private static List<StealthIntelSightingDto> ExtractOwnStealthIntelSightings(
            AIEmpire me,
            AIWorldSnapshot worldSnap,
            int worldSize,
            HashSet<int> knownOtherMajors)
        {
            var intels = me.StealthArmyIntels;
            if (intels == null) return null;

            var results = new List<StealthIntelSightingDto>();
            if (intels.Length == 0) return results;
            if (intels.Data == null || intels.Length < 0 || intels.Length > intels.Data.Length) return null;

            int count = intels.Length;
            var tiles = worldSnap.Tiles;
            for (int i = 0; i < count; i++)
            {
                var item = intels.Data[i];
                if (item.TileIndex < 0 || item.TileIndex >= worldSize) continue;

                int? col = null;
                int? row = null;
                if (tiles != null && item.TileIndex < tiles.Length)
                {
                    var wp = tiles[item.TileIndex].WorldPosition;
                    col = wp.Column;
                    row = wp.Row;
                }

                int? filteredEmpire = knownOtherMajors.Contains(item.EmpireIndex) ? (int?)item.EmpireIndex : null;
                results.Add(new StealthIntelSightingDto
                {
                    TileIndex = item.TileIndex,
                    Column = col,
                    Row = row,
                    EmpireIndex = filteredEmpire
                });
            }

            return results;
        }

        private static AgentCapSummaryDto ExtractOwnAgentCap(object simMe)
        {
            if (simMe == null) return null;
            return new AgentCapSummaryDto
            {
                AgentHardCap = ReadFieldExact(simMe, FiMajorAgentHardCap),
                AgentCountingTowardHardCap = ReadFieldExact(simMe, FiMajorAgentCounting),
                OverallQueuedAgent = ReadFieldExact(simMe, FiMajorOverallQueuedAgent),
                StealthDetectionGlobalBonusExact = ReadFieldExact(simMe, FiMajorStealthDetectGlobal),
                BonusSciencePerIntelCollectExact = ReadFieldExact(simMe, FiMajorBonusSciIntel),
                BonusInfluencePerIntelCollectExact = ReadFieldExact(simMe, FiMajorBonusInfIntel),
                BonusLeveragePerBattleWinWithoutLossExact = ReadFieldExact(simMe, FiMajorBonusLevBattle),
                LeverageActionCostMultiplierExact = ReadFieldExact(simMe, FiMajorLevCostMult)
            };
        }

        private static List<BilateralWarExhaustionDto> ExtractDiplomaticExhaustionAndLogs(
            int viewerIndex,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            HashSet<int> knownOtherMajors)
        {
            if (me?.EmbassiesByEmpireIndex == null || gameSnap == null) return null;

            var results = new List<BilateralWarExhaustionDto>();
            var uiRelations = knownOtherMajors.Count == 0 ? null : ReadViewerRelations(viewerIndex,gameSnap.Turn);
            for (int otherIndex = 0; otherIndex < me.EmbassiesByEmpireIndex.Length; otherIndex++)
            {
                var emb = me.EmbassiesByEmpireIndex[otherIndex];
                if (emb == null || !knownOtherMajors.Contains(otherIndex) ||
                    !DiplomaticViewerRules.BoundContact(
                        viewerIndex, otherIndex, emb.OwnerEmpireIndex, emb.OtherEmpireIndex, emb.IsKnown) ||
                    DiplomacyRelationFacts.FullyKnown(emb) != true)
                {
                    continue;
                }

                if (!DiplomacyL1Access.TryGetRelationContext(
                        viewerIndex, otherIndex, out object simRelation, out object viewerAmbassy))
                {
                    continue;
                }

                if (!VerifyBilateralRelationPair(simRelation, viewerIndex, otherIndex))
                    continue;

                object safeAmbassy = VerifyViewerAmbassy(viewerAmbassy, viewerIndex, otherIndex) ? viewerAmbassy : null;

                results.Add(new BilateralWarExhaustionDto
                {
                    OtherEmpireIndex = otherIndex,
                    TimeoutEndTurn = ReadFieldExactInt(safeAmbassy, FiAmbassyTimeoutEndTurn),
                    NumberOfTurnsBeforeCanProposeAgain = safeAmbassy == null ? null :
                        ProposalClock(uiRelations, viewerIndex, otherIndex),
                    AllOutWarTurnsAtZeroWarSupport = ReadFieldExactInt(safeAmbassy, FiAmbassyAllOutWarTurnsAtZeroWs),
                    AllOutWarWhitePeaceRefusedCount = ReadFieldExactInt(safeAmbassy, FiAmbassyAllOutWarWhitePeaceRefused),
                    AllOutWarSurrenderRefusedCount = ReadFieldExactInt(safeAmbassy, FiAmbassyAllOutWarSurrenderRefused),
                    AllOutWarTurnsWithoutMoral = ReadFieldExactInt(safeAmbassy, FiAmbassyAllOutWarTurnsWithoutMoral),
                    AllOutWarOtherTurnsWithoutMoral = ReadFieldExactInt(safeAmbassy, FiAmbassyAllOutWarOtherTurnsWithoutMoral),
                    AllOutWarMoralPenaltyExact = ReadFieldExact(safeAmbassy, FiAmbassyAllOutWarMoralPenalty),
                    AllOutWarStabilityPenaltyMultiplierExact = ReadFieldExact(safeAmbassy, FiAmbassyAllOutWarStabilityPenaltyMult),
                    WarScoreGlobalMultiplierExact = ReadFieldExact(safeAmbassy, FiAmbassyWarScoreGlobalMult),
                    RecentLogEntries = RunSafe(() => ExtractRecentLogEntries(simRelation, viewerIndex, otherIndex))
                });
            }

            return results;
        }

        private static bool VerifyOwnSettlementSlot(
            object simSett,
            ulong expectedGuid,
            int expectedSlot,
            int viewerIndex)
        {
            if (simSett == null || SettlementSimType == null || !SettlementSimType.IsInstanceOfType(simSett)) return false;
            if (ReadEntityGuid(simSett) != expectedGuid) return false;
            int? slot = ReadFastInt(simSett, FastReadSettlementPoolIndex, FiSettlementPoolIndex);
            if (!slot.HasValue || slot.Value != expectedSlot)
                return false;
            object empRef = FiSettlementEmpireRef != null ? FiSettlementEmpireRef.GetValue(simSett) : null;
            object ownerEmp = empRef != null && PiSettlementEmpireEntity != null ? PiSettlementEmpireEntity.GetValue(empRef, null) : null;
            return ReadEmpireIndex(ownerEmp) == viewerIndex;
        }

        private static bool VerifyBilateralRelationPair(object simRelation, int viewerIndex, int otherIndex)
        {
            if (simRelation == null || FiRelationLeftEmpireIndex == null || FiRelationRightEmpireIndex == null)
                return false;
            try
            {
                if (!(FiRelationLeftEmpireIndex.GetValue(simRelation) is int left) ||
                    !(FiRelationRightEmpireIndex.GetValue(simRelation) is int right))
                {
                    return false;
                }
                return (left == viewerIndex && right == otherIndex) ||
                       (left == otherIndex && right == viewerIndex);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return false;
            }
        }

        // Synchronize writes this viewer's relation array into a fresh native summary.
        // Only read the bound bilateral clock after checking the actual pair and contact.
        // The engine UI value can be negative. Do not clamp it or recompute a countdown.
        private static class RelationSummaryAccess
        {
            internal static readonly MethodInfo Initialize = AccessTools.Method(typeof(DiplomaticEmpireSummary), "Initialize", Type.EmptyTypes);
            internal static readonly MethodInfo Synchronize = MajorEmpireSimType == null ? null :
                AccessTools.Method(typeof(DiplomaticEmpireSummary), "Synchronize", new [] { MajorEmpireSimType });
        }

        private static DiplomaticRelationSummaryInfo[] ReadViewerRelations(int viewer, int turn)
        {
            try
            {
                object self=SandboxAccess.TryGetSimMajorEmpire(viewer);
                if (self == null || ReadEmpireIndex(self) != viewer || RelationSummaryAccess.Initialize == null ||
                    RelationSummaryAccess.Synchronize == null) return null;
                object summary=new DiplomaticEmpireSummary();
                RelationSummaryAccess.Initialize.Invoke(summary, null);
                RelationSummaryAccess.Synchronize.Invoke(summary,new [] {self});
                var native=(DiplomaticEmpireSummary)summary;
                return native.OwnerEmpireIndex == viewer && native.Turn == turn ? native.RelationSummaries : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static int? ProposalClock(DiplomaticRelationSummaryInfo[] rows,int viewer,int other)
        {
            if (rows == null || other < 0 || other >= rows.Length || other == viewer) return null;
            var peer=rows[other];
            if (peer.OwnerEmpireIndex!=viewer || peer.OtherEmpireIndex!=other) return null;
            return peer.NumberOfTurnsBeforeCanProposeAgain;
        }

        private static bool VerifyViewerAmbassy(object viewerAmbassy, int viewerIndex, int otherIndex)
        {
            if (viewerAmbassy == null || FiAmbassyMyEmpireRef == null || FiAmbassyOtherEmpireRef == null ||
                PiAmbassyMyEmpireEntity == null || PiAmbassyOtherEmpireEntity == null)
            {
                return false;
            }
            try
            {
                object myRef = FiAmbassyMyEmpireRef.GetValue(viewerAmbassy);
                object otherRef = FiAmbassyOtherEmpireRef.GetValue(viewerAmbassy);
                object myEmp = myRef != null ? PiAmbassyMyEmpireEntity.GetValue(myRef, null) : null;
                object otherEmp = otherRef != null ? PiAmbassyOtherEmpireEntity.GetValue(otherRef, null) : null;
                return ReadEmpireIndex(myEmp) == viewerIndex && ReadEmpireIndex(otherEmp) == otherIndex;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return false;
            }
        }

        private static List<DiplomaticLogEntryDto> ExtractRecentLogEntries(
            object simRelation,
            int viewerIndex,
            int otherIndex)
        {
            if (simRelation == null || FiRelationLogEntries == null) return null;

            var logList = FiRelationLogEntries.GetValue(simRelation) as ListOfStruct<DiplomaticLogEntry>;
            if (logList == null || logList.Length < 0 ||
                (logList.Length > 0 && (logList.Data==null || logList.Length>logList.Data.Length))) return null;

            var ordered = new List<IndexedLogEntry>();
            if (logList.Data != null && logList.Length > 0)
            {
                int count = logList.Length;
                for (int i = 0; i < count; i++)
                {
                    var raw = logList.Data[i];
                    if (raw.LogEntryType == DiplomaticLogEntryType.None) continue;

                    // Strictly filter to this met bilateral pair: never expose a third-party empire index.
                    int initiator = raw.InitiatorEmpireIndex;
                    if (initiator >= 0 && initiator != viewerIndex && initiator != otherIndex)
                        continue;

                    ordered.Add(new IndexedLogEntry { OriginalIndex = i, Entry = raw });
                }
            }

            ordered.Sort((a, b) =>
            {
                int turnCmp = a.Entry.TurnNumber.CompareTo(b.Entry.TurnNumber);
                return turnCmp != 0 ? turnCmp : a.OriginalIndex.CompareTo(b.OriginalIndex);
            });

            var results = new List<DiplomaticLogEntryDto>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                var raw = ordered[i].Entry;
                int? initiator = (raw.InitiatorEmpireIndex == viewerIndex || raw.InitiatorEmpireIndex == otherIndex)
                    ? (int?)raw.InitiatorEmpireIndex
                    : null;

                // Verified via Cecil IL: only DiplomaticLogEntryType.InfluenceEvent populates InfluenceType;
                // DiplomaticTransaction/GrievanceTransaction leave it default 0 (BattleWon), and ResourceTrade/MoodMessage write Count (45).
                string influenceType = (raw.LogEntryType == DiplomaticLogEntryType.InfluenceEvent &&
                                        raw.InfluenceType != DiplomaticMoralInfluenceType.Count &&
                                        Enum.IsDefined(typeof(DiplomaticMoralInfluenceType), raw.InfluenceType))
                    ? NativeFlags.Describe(raw.InfluenceType)
                    : null;

                results.Add(new DiplomaticLogEntryDto
                {
                    TurnNumber = raw.TurnNumber >= 0 ? (int?)raw.TurnNumber : null,
                    InitiatorEmpireIndex = initiator,
                    LogEntryType = NativeFlags.Describe(raw.LogEntryType),
                    InfluenceType = influenceType,
                    DiplomaticParameter = raw.DiplomaticParameter,
                    DiplomaticParameterName = ResolveLogParameterName(raw.LogEntryType, raw.DiplomaticParameter),
                    SecondaryParameter = raw.SecondaryParameter,
                    InitiatorMoralDeltaExact = NativeValue.Exact(raw.InitiatorMoralDelta),
                    OtherMoralDeltaExact = NativeValue.Exact(raw.OtherMoralDelta)
                });
            }

            return results;
        }

        private static string ResolveLogParameterName(DiplomaticLogEntryType entryType, int param)
        {
            switch (entryType)
            {
                case DiplomaticLogEntryType.DiplomaticTransaction:
                    return Enum.IsDefined(typeof(DiplomaticAction), param)
                        ? NativeFlags.Describe((DiplomaticAction)param)
                        : null;
                case DiplomaticLogEntryType.ResourceTrade:
                    // Engine bug B1: OrderBuyAllTradeResourceAccesses logs hardcoded DiplomaticParameter == 65.
                    if (param == 65) return "unknown/category (engine bug B1 hardcoded 65)";
                    if (!Enum.IsDefined(typeof(ResourceType), param)) return null;
                    string rawRes = NativeFlags.Describe((ResourceType)param);
                    if (string.IsNullOrEmpty(rawRes)) return null;
                    string locRes = ResolveResourceLocalizedTitle(rawRes, null);
                    return !string.IsNullOrEmpty(locRes) ? (locRes + " (" + rawRes + ")") : rawRes;
                case DiplomaticLogEntryType.MoodMessage:
                    return Enum.IsDefined(typeof(AIMoodMessage), param)
                        ? NativeFlags.Describe((AIMoodMessage)param)
                        : null;
                case DiplomaticLogEntryType.GrievanceTransaction:
                    return Enum.IsDefined(typeof(DiplomaticGrievanceAction), param)
                        ? NativeFlags.Describe((DiplomaticGrievanceAction)param)
                        : null;
                default:
                    return null;
            }
        }

        private static List<ResourceAccessDetailDto> MapResourceAccessArray(ResourceAccessInfo[] items)
        {
            if (items == null) return null;
            var result = new List<ResourceAccessDetailDto>();
            for (int i = 0; i < items.Length; i++)
            {
                var r = items[i];
                string rawCode = NativeFlags.Describe(r.Resource);
                string rawDef = StaticString.IsNullOrEmpty(r.ResourceDefinitionName)
                    ? null
                    : r.ResourceDefinitionName.ToString();

                // Preserve the two engine keys. Localized text belongs in the client.
                result.Add(new ResourceAccessDetailDto
                {
                    Resource = rawCode,
                    ResourceDefinitionName = rawDef,
                    MinimalLevelAccessExact = NativeValue.Exact(r.MinimalLevelAccess),
                    OptimalLevelAccessExact = NativeValue.Exact(r.OptimalLevelAccess)
                });
            }
            return result;
        }

        internal static string ResolveResourceLocalizedTitle(string rawCode, string rawDef)
        {
            try
            {
                string ledgerDef = !string.IsNullOrWhiteSpace(rawDef)
                    ? rawDef
                    : (!string.IsNullOrWhiteSpace(rawCode) ? ResourceAliases.LedgerName(rawCode) : null);

                if (!string.IsNullOrWhiteSpace(ledgerDef))
                {
                    string loc = LocalizationResolver.Localize(new StaticString(ledgerDef));
                    if (IsUsableLocalizedTitle(loc, ledgerDef, rawCode))
                        return loc.Trim();
                }

                if (!string.IsNullOrWhiteSpace(rawCode))
                {
                    string loc = LocalizationResolver.Localize(new StaticString(rawCode));
                    if (IsUsableLocalizedTitle(loc, ledgerDef, rawCode))
                        return loc.Trim();
                }
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal
            }
            return null;
        }

        private static bool IsUsableLocalizedTitle(string candidate, string rawDef, string rawCode)
        {
            if (string.IsNullOrWhiteSpace(candidate)) return false;
            string trimmed = candidate.Trim();
            if (trimmed.StartsWith("%", StringComparison.Ordinal)) return false;
            if (!string.IsNullOrWhiteSpace(rawDef) && string.Equals(trimmed, rawDef, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrWhiteSpace(rawCode) && string.Equals(trimmed, rawCode, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        internal static Func<object, FixedPoint> CompileFixedPointGetter(FieldInfo fi)
        {
            if (fi == null || fi.IsStatic || fi.DeclaringType == null) return null;
            try
            {
                bool isDirect = fi.FieldType == typeof(FixedPoint);
                MethodInfo getVal = null;
                if (!isDirect)
                {
                    if (fi.FieldType != typeof(Property) && fi.FieldType != typeof(EditableProperty))
                        return null;
                    getVal = fi.FieldType.GetProperty("Value", BindingFlags.Public | BindingFlags.Instance)?.GetGetMethod();
                    if (getVal == null) return null;
                }
                var dm = new DynamicMethod("LwtFp_" + fi.Name, typeof(FixedPoint), new[] { typeof(object) }, typeof(LateWarTelemetryExtractor).Module, true);
                var il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, fi.DeclaringType);
                if (isDirect)
                {
                    il.Emit(OpCodes.Ldfld, fi);
                }
                else
                {
                    il.Emit(OpCodes.Ldflda, fi);
                    il.Emit(OpCodes.Call, getVal);
                }
                il.Emit(OpCodes.Ret);
                return (Func<object, FixedPoint>)dm.CreateDelegate(typeof(Func<object, FixedPoint>));
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return null;
            }
        }

        internal static Func<object, T> CompileFieldGetter<T>(FieldInfo fi)
        {
            if (fi == null || fi.IsStatic || fi.DeclaringType == null || fi.FieldType != typeof(T)) return null;
            try
            {
                var dm = new DynamicMethod("LwtFld_" + fi.Name, typeof(T), new[] { typeof(object) }, typeof(LateWarTelemetryExtractor).Module, true);
                var il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Castclass, fi.DeclaringType);
                il.Emit(OpCodes.Ldfld, fi);
                il.Emit(OpCodes.Ret);
                return (Func<object, T>)dm.CreateDelegate(typeof(Func<object, T>));
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return null;
            }
        }

        internal static decimal? ReadFastExact(object target, Func<object, FixedPoint> fast, FieldInfo fallback)
        {
            if (target == null) return null;
            if (fast != null)
            {
                try { return NativeValue.Exact(fast(target)); }
                catch { CaptureDiagnostics.Unavailable(); return null; }
            }
            return ReadFieldExact(target, fallback);
        }

        internal static int? ReadFastInt(object target, Func<object, int> fast, FieldInfo fallback)
        {
            if (target == null) return null;
            if (fast != null)
            {
                try { return fast(target); }
                catch { CaptureDiagnostics.Unavailable(); return null; }
            }
            if (fallback == null) return null;
            try { return fallback.GetValue(target) is int v ? (int?)v : null; }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        internal static bool? ReadFastBool(object target, Func<object, bool> fast, FieldInfo fallback)
        {
            if (target == null) return null;
            if (fast != null)
            {
                try { return fast(target); }
                catch { CaptureDiagnostics.Unavailable(); return null; }
            }
            return ReadFieldBool(target, fallback);
        }

        internal static ulong ReadEntityGuid(object simEntity)
        {
            if (simEntity == null) return 0UL;
            if (FastReadSimEntityGuid != null)
            {
                try { return (ulong)FastReadSimEntityGuid(simEntity); }
                catch { return 0UL; }
            }
            if (FiSimEntityGuid == null) return 0UL;
            try
            {
                if (FiSimEntityGuid.GetValue(simEntity) is SimulationEntityGUID guid)
                    return (ulong)guid;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal
            }
            return 0UL;
        }

        internal static int? ReadEmpireIndex(object simEmpire)
        {
            return ReadFastInt(simEmpire, FastReadEmpireIndex, FiEmpireIndex);
        }

        internal static decimal? ReadFieldExact(object target, FieldInfo field)
        {
            if (target == null || field == null) return null;
            try
            {
                object boxed = field.GetValue(target);
                if (boxed is int nativeInt) return nativeInt;
                if (boxed is FixedPoint fp) return NativeValue.Exact(fp);
                if (boxed is Property prop) return NativeValue.Exact(prop.Value);
                if (boxed is EditableProperty eprop) return NativeValue.Exact(eprop.Value);
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); // Non-fatal: fail-closed to null
            }
            return null;
        }

        internal static int? ReadFieldExactInt(object target, FieldInfo field)
        {
            decimal? exact = ReadFieldExact(target, field);
            if (!exact.HasValue || decimal.Truncate(exact.Value) != exact.Value ||
                exact.Value < int.MinValue || exact.Value > int.MaxValue)
            {
                return null;
            }
            return (int)exact.Value;
        }

        internal static bool? ReadFieldBool(object target, FieldInfo field)
        {
            if (target == null || field == null) return null;
            try
            {
                return field.GetValue(target) is bool val ? (bool?)val : null;
            }
            catch
            {
                CaptureDiagnostics.Unavailable(); return null;
            }
        }

        private static List<object> ReadCollectionUnits(object simCollection) =>
            simCollection == null || FiUnitColUnits == null
                ? new List<object>()
                : SandboxAccess.ReadReferenceCollection(FiUnitColUnits.GetValue(simCollection));

        private static int? ReadUnitOwnerEmpireIndex(object simUnit)
        {
            if (simUnit == null || FiUnitCollectionRef == null || PiUnitCollectionEntity == null) return null;
            try
            {
                object colRef = FiUnitCollectionRef.GetValue(simUnit);
                object col = colRef != null ? PiUnitCollectionEntity.GetValue(colRef, null) : null;
                if (col == null || FiUnitColEmpireRef == null || PiUnitColEmpireEntity == null) return null;
                object empRef = FiUnitColEmpireRef.GetValue(col);
                object emp = empRef != null ? PiUnitColEmpireEntity.GetValue(empRef, null) : null;
                return ReadEmpireIndex(emp);
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool? ReadUnitHasStatus(object simUnit, FieldInfo staticStatusField)
        {
            if (simUnit == null || staticStatusField == null || MiSimEntityHasStatus == null) return null;
            try
            {
                if (!(staticStatusField.GetValue(null) is StaticString statusName) || StaticString.IsNullOrEmpty(statusName))
                    return null;
                return MiSimEntityHasStatus.Invoke(simUnit, new object[] { statusName }) is bool has ? (bool?)has : null;
            }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool? ReadIsTakingSpyHuntDamage(object simUnit)
        {
            if (simUnit == null || MiDodIsTakingSpyHuntDamage == null) return null;
            try { return MiDodIsTakingSpyHuntDamage.Invoke(null, new object[] { simUnit }) is bool taking ? (bool?)taking : null; }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private struct IndexedLogEntry
        {
            public int OriginalIndex;
            public DiplomaticLogEntry Entry;
        }
    }
}
