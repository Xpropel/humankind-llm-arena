using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmbassy = Amplitude.Mercury.Interop.AI.Data.DiplomaticEmbassy;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using SimFailureFlags = Amplitude.Mercury.Simulation.FailureFlags;

namespace HumankindLLMBridge
{
    internal static partial class SandboxOrderDiagnostics
    {
        // Local reflection handles (*DiploExp) declared in strict topological order.
        // Zero cross-partial static-readonly initializer dependencies.
        private static readonly Type TSandboxDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
        private static readonly Type TEmpireDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
        private static readonly Type TMajorEmpireDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.MajorEmpire");
        private static readonly Type TAgencyDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Agency");
        private static readonly Type TSettlementDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly Type TArmyDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Army");
        private static readonly Type TTradeControllerDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.TradeController");
        private static readonly Type TBaseTradeRelationDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BaseTradeRelation");
        private static readonly Type TDiplomaticAncillaryDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAncillary");
        private static readonly Type TDiplomaticRelationDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticRelation");
        private static readonly Type TBaseDiplomaticStateDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BaseDiplomaticState");
        private static readonly Type TDeptForeignAffairsDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfForeignAffairs");
        private static readonly Type TArmyActionHelperDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ArmyActionHelper");
        private static readonly Type TInternationalAncillaryDiploExp = AccessTools.TypeByName("Amplitude.Mercury.Simulation.InternationalAncillary");

        private static readonly FieldInfo FiSandboxTradeControllerDiploExp = FieldDiploExp(TSandboxDiploExp, "TradeController");
        private static readonly FieldInfo FiSandboxDiplomaticAncillaryDiploExp = FieldDiploExp(TSandboxDiploExp, "DiplomaticAncillary");
        private static readonly FieldInfo FiSandboxInternationalAncillaryDiploExp = FieldDiploExp(TSandboxDiploExp, "InternationalAncillary");
        private static readonly FieldInfo FiSandboxEmpiresDiploExp = FieldDiploExp(TSandboxDiploExp, "Empires");
        private static readonly FieldInfo FiSandboxMinorEmpiresDiploExp = FieldDiploExp(TSandboxDiploExp, "MinorEmpires");
        private static readonly FieldInfo FiEmpireIndexDiploExp = FieldDiploExp(TEmpireDiploExp, "Index");
        private static readonly FieldInfo FiAgencyEmpireDiploExp = FieldDiploExp(TAgencyDiploExp, "Empire");
        private static readonly FieldInfo FiMajorRelationsDiploExp = FieldDiploExp(TMajorEmpireDiploExp, "DiplomaticRelationByOtherEmpireIndex");
        private static readonly FieldInfo FiSettlementEmpireDiploExp = FieldDiploExp(TSettlementDiploExp, "Empire");
        private static readonly FieldInfo FiArmyEmpireDiploExp = FieldDiploExp(TArmyDiploExp, "Empire");
        private static readonly FieldInfo FiArmyWorldPositionDiploExp = FieldDiploExp(TArmyDiploExp, "WorldPosition");
        private static readonly PropertyInfo PiRefEmpireEntityDiploExp = FiSettlementEmpireDiploExp != null
            ? FiSettlementEmpireDiploExp.FieldType.GetProperty("Entity", BindingFlags.Instance | BindingFlags.Public)
            : null;

        private static readonly FieldInfo FiPathAsPathNodeDiploExp = FieldDiploExp(TBaseTradeRelationDiploExp, "PathAsPathNode");
        private static readonly FieldInfo FiPathNodeLengthDiploExp = FieldDiploExp(FiPathAsPathNodeDiploExp?.FieldType, "Length");
        private static readonly PropertyInfo PiTradeRoadStatusDiploExp = TBaseTradeRelationDiploExp != null
            ? AccessTools.Property(TBaseTradeRelationDiploExp, "TradeRoadStatus")
            : null;
        private static readonly MethodInfo MiGetExternalTradeRelationDiploExp = LookupDiploExp(
            TTradeControllerDiploExp, "GetExternalTradeRelation", typeof(int), typeof(int));
        private static readonly MethodInfo MiGetTradeFailureFlagsDiploExp = LookupDiploExp(
            TTradeControllerDiploExp, "GetTradeFailureFlags", TMajorEmpireDiploExp, TEmpireDiploExp, typeof(ResourceType), typeof(int));
        private static readonly MethodInfo MiGetBuyAllAccessesFailureFlagsDiploExp = LookupDiploExp(
            TTradeControllerDiploExp, "GetBuyAllAccessesFailureFlags", TMajorEmpireDiploExp, TEmpireDiploExp, typeof(ResourceCategory));
        private static readonly MethodInfo MiGetIncreaseTradeFailureFlagsDiploExp = LookupDiploExp(
            TTradeControllerDiploExp, "GetIncreaseTradeFailureFlags", TMajorEmpireDiploExp, TEmpireDiploExp, typeof(ResourceType), typeof(FixedPoint));
        private static readonly MethodInfo MiGetDecreaseTradeFailureFlagsDiploExp = LookupDiploExp(
            TTradeControllerDiploExp, "GetDecreaseTradeFailureFlags", TMajorEmpireDiploExp, TEmpireDiploExp, typeof(ResourceType), typeof(FixedPoint));
        private static readonly MethodInfo MiHasTradeCategoryAbilityDiploExp = LookupDiploExp(
            TTradeControllerDiploExp, "HasDiplomaticAbilityToTradeResourceCategory", TMajorEmpireDiploExp, TEmpireDiploExp, typeof(ResourceCategory));

        private static readonly FieldInfo FiRelationLeftEmpireIndexDiploExp = FieldDiploExp(TDiplomaticRelationDiploExp, "LeftEmpireIndex");
        private static readonly FieldInfo FiRelationRightEmpireIndexDiploExp = FieldDiploExp(TDiplomaticRelationDiploExp, "RightEmpireIndex");
        private static readonly FieldInfo FiRelationStateDiploExp = FieldDiploExp(TDiplomaticRelationDiploExp, "DiplomaticState");
        private static readonly MethodInfo MiCheckGrievanceSingleDiploExp = LookupDiploExp(
            TBaseDiplomaticStateDiploExp, "CheckPrerequisitesFor", typeof(DiplomaticGrievanceAction), typeof(int), typeof(int));
        private static readonly MethodInfo MiCheckGrievanceBatchDiploExp = LookupDiploExp(
            TBaseDiplomaticStateDiploExp, "CheckPrerequisitesFor", typeof(DiplomaticGrievanceAction), typeof(int),
            typeof(DiplomaticGrievanceActionFailureFlags).MakeByRefType(),
            typeof(DiplomaticGrievanceActionFailureFlags[]).MakeByRefType());

        private static readonly FieldInfo FiGiftAllocatorDiploExp = FieldDiploExp(TDiplomaticAncillaryDiploExp, "GiftAllocator");
        private static readonly MethodInfo MiGetGiftFimsFailureFlagsDiploExp = LookupDiploExp(
            TDiplomaticAncillaryDiploExp, "GetGiftFimsFailureFlags", typeof(int), typeof(GiftFimsInfo.CurrencyTypes), typeof(FixedPoint));
        private static readonly MethodInfo MiGetEntityGiftFailureFlagsDiploExp = LookupDiploExp(
            TDiplomaticAncillaryDiploExp, "GetEntityFailureFlags", typeof(int), typeof(int), typeof(ulong));

        private static readonly MethodInfo MiFillPatronizeMinorFailuresDiploExp = LookupDiploExp(
            TDeptForeignAffairsDiploExp, "FillPatronizeMinorEmpireFailures",
            TMajorEmpireDiploExp, TEmpireDiploExp, typeof(SimFailureFlags).MakeByRefType());
        private static readonly MethodInfo MiFillEnactMinorTreatyFailuresDiploExp = LookupDiploExp(
            TDeptForeignAffairsDiploExp, "FillEnactMinorEmpireTreatyFailures",
            TMajorEmpireDiploExp, TEmpireDiploExp, typeof(MinorTreaty), typeof(SimFailureFlags).MakeByRefType());

        private static readonly MethodInfo MiFillGiveCampFailuresDiploExp = LookupDiploExp(
            TArmyActionHelperDiploExp, "FillGiveCampFailures",
            TEmpireDiploExp, TArmyDiploExp, typeof(ArmyActionFailureFlags).MakeByRefType());
        private static readonly MethodInfo MiFillRentArmyFailuresDiploExp = LookupDiploExp(
            TArmyActionHelperDiploExp, "FillRentArmyFailures",
            TEmpireDiploExp, TArmyDiploExp, typeof(ArmyActionFailureFlags).MakeByRefType(), typeof(FixedPoint).MakeByRefType());

        private static readonly MethodInfo MiGetStartCivicVoteFailureFlagsDiploExp = LookupDiploExp(
            TInternationalAncillaryDiploExp, "GetStartCivicVoteFailureFlags", typeof(int), typeof(StaticString));
        private static readonly MethodInfo MiGetInternationalActionFailureFlagsDiploExp = LookupDiploExp(
            TInternationalAncillaryDiploExp, "GetInternationalActionFailureFlags", typeof(int), typeof(OrderInternationalAction));

        private static FieldInfo FieldDiploExp(Type type, string name) =>
            type == null ? null : AccessTools.Field(type, name);

        private static MethodInfo LookupDiploExp(Type type, string name, params Type[] signature) =>
            type == null || signature.Any(t => t == null) ? null : AccessTools.Method(type, name, signature);

        /// <summary>
        /// Native read-only diagnostics for all remaining Diplomacy, Trade, Gift, Grievance,
        /// Independent People (Minor), and International Congress orders dispatched by the Bridge.
        /// Every call enforces seat ownership and FoW/known-counterpart verification before invoking
        /// any native validator or failure-flag helper.
        /// </summary>
        internal static void ReadDiplomacyExpanded(List<OrderValidationReading> rows, int seat, Order order)
        {
            if (rows == null || order == null || seat < 0) return;
            switch (order)
            {
                case OrderSetTradeResourceAccessCount tradeSet:
                    ReadTradeSetOrderDiploExp(rows, seat, tradeSet);
                    break;
                case OrderBuyAllTradeResourceAccesses tradeBuyAll:
                    ReadTradeBuyAllOrderDiploExp(rows, seat, tradeBuyAll);
                    break;
                case OrderExecuteGrievanceAction grievanceSingle:
                    ReadGrievanceSingleOrderDiploExp(rows, seat, grievanceSingle);
                    break;
                case OrderExecuteGrievanceActionBatch grievanceBatch:
                    ReadGrievanceBatchOrderDiploExp(rows, seat, grievanceBatch);
                    break;
                case OrderUpdateGiftFimsInfo giftFims:
                    ReadGiftFimsOrderDiploExp(rows, seat, giftFims);
                    break;
                case OrderUpdateGiftInfo giftEntity:
                    ReadGiftEntityOrderDiploExp(rows, seat, giftEntity);
                    break;
                case OrderPatronizeMinorEmpire patronizeMinor:
                    ReadPatronizeMinorOrderDiploExp(rows, seat, patronizeMinor);
                    break;
                case OrderEnactTreatyMinorEmpire minorTreaty:
                    ReadMinorTreatyOrderDiploExp(rows, seat, minorTreaty);
                    break;
                case OrderGiveCampToMinorFaction giveCamp:
                    ReadGiveCampOrderDiploExp(rows, seat, giveCamp);
                    break;
                case OrderRentArmy rentArmy:
                    ReadRentArmyOrderDiploExp(rows, seat, rentArmy);
                    break;
                case OrderStartCivicVote startCivic:
                    ReadStartCivicVoteOrderDiploExp(rows, seat, startCivic);
                    break;
                case OrderInternationalAction intlAction:
                    ReadInternationalActionOrderDiploExp(rows, seat, intlAction);
                    break;
            }
        }

        private static void RecordDiploExp(
            List<OrderValidationReading> rows, string source, bool? accepted, List<EngineFlags> masks = null)
        {
            if (!accepted.HasValue && masks == null) return;
            rows.Add(new OrderValidationReading { Source = source, Accepted = accepted, Masks = masks });
        }

        private static void RecordMaskDiploExp(
            List<OrderValidationReading> rows, string source, object rawFlags, bool? accepted = null)
        {
            var mask = NativeFlags.Read(rawFlags);
            RecordDiploExp(rows, source, accepted, mask == null ? null : new List<EngineFlags> { mask });
        }

        private static void RecordArmyMasksDiploExp(
            List<OrderValidationReading> rows, string source, ArmyActionFailureFlags rawFlags, bool? accepted = null)
        {
            var masks = OrderExecutor.PlayerFlags(rawFlags);
            RecordDiploExp(rows, source, accepted, masks);
        }

        private static object OwnAgencyDiploExp(int seat, string agencyField)
        {
            var actor = SandboxAccess.TryGetSimMajorEmpire(seat);
            if (actor == null) return null;
            var agency = FieldDiploExp(actor.GetType(), agencyField)?.GetValue(actor);
            return agency != null && ReferenceEquals(FiAgencyEmpireDiploExp?.GetValue(agency), actor) ? agency : null;
        }

        private static void InvokeValidateDiploExp(
            List<OrderValidationReading> rows, int seat, string agencyField, Order order)
        {
            var agency = OwnAgencyDiploExp(seat, agencyField);
            if (agency == null) return;
            string name = "Validate" + order.GetType().Name;
            var method = LookupDiploExp(agency.GetType(), name, order.GetType());
            if (method?.ReturnType == typeof(bool) && InvokeSync(method, agency, new object[] { order }) is bool ok)
                RecordDiploExp(rows, agencyField + "." + name, ok);
        }

        private static AIEmpire FindLivingMajorDiploExp(int seat)
        {
            var majors = AISnapshots.Game?.MajorEmpires;
            if (majors == null || seat < 0) return null;
            AIEmpire found = null;
            for (int i = 0; i < majors.Length; i++)
            {
                var e = majors[i];
                if (e == null || e.EmpireIndex != seat) continue;
                if (found != null) return null;
                found = e;
            }
            return found != null && found.IsAlive ? found : null;
        }

        private static AIEmbassy ReviewedEmbassyDiploExp(int seat, int other)
        {
            if (seat < 0 || other < 0 || other == seat) return null;
            var actor = FindLivingMajorDiploExp(seat);
            if (actor?.EmbassiesByEmpireIndex == null || other >= actor.EmbassiesByEmpireIndex.Length) return null;
            var embassy = actor.EmbassiesByEmpireIndex[other];
            return embassy?.Relation != null && embassy.IsKnown &&
                embassy.OwnerEmpireIndex == seat && embassy.OtherEmpireIndex == other &&
                embassy.OtherEmpire?.EmpireIndex == other && embassy.OtherEmpire.IsAlive
                ? embassy : null;
        }

        private static bool KnownMajorOrSelfDiploExp(int seat, int other) =>
            other == seat || ReviewedEmbassyDiploExp(seat, other) != null;

        private static bool KnownMinorDiploExp(int seat, int minorIndex, out object simMajor, out object simMinor)
        {
            simMajor = null;
            simMinor = null;
            if (seat < 0 || minorIndex < 0) return false;
            var game = AISnapshots.Game;
            var me = FindLivingMajorDiploExp(seat);
            if (game?.MinorEmpires == null || me == null) return false;
            var peer = Array.Find(game.MinorEmpires, m => m != null && m.EmpireIndex == minorIndex && m.IsAlive);
            if (peer == null || (peer.MajorEmpireMet & me.EmpireBits) == 0 ||
                peer.RelationPerMajorEmpire == null || seat >= peer.RelationPerMajorEmpire.Length)
                return false;
            var majorObj = SandboxAccess.TryGetSimMajorEmpire(seat);
            if (majorObj == null || !(FiEmpireIndexDiploExp?.GetValue(majorObj) is int majorIdx) || majorIdx != seat)
                return false;
            if (!(FiSandboxMinorEmpiresDiploExp?.GetValue(null) is Array minors)) return false;
            for (int i = 0; i < minors.Length; i++)
            {
                var m = minors.GetValue(i);
                if (m != null && FiEmpireIndexDiploExp?.GetValue(m) is int idx && idx == minorIndex)
                {
                    simMajor = majorObj;
                    simMinor = m;
                    return true;
                }
            }
            return false;
        }

        private static bool TryGetSimEmpireDiploExp(int empireIndex, out object simEmpire)
        {
            simEmpire = null;
            if (empireIndex < 0 || !(FiSandboxEmpiresDiploExp?.GetValue(null) is Array empires) ||
                empireIndex >= empires.Length)
                return false;
            var obj = empires.GetValue(empireIndex);
            if (obj == null || !(FiEmpireIndexDiploExp?.GetValue(obj) is int idx) || idx != empireIndex)
                return false;
            simEmpire = obj;
            return true;
        }

        private static bool TryGetSimRelationDiploExp(int seat, int peer, out object relation)
        {
            relation = null;
            if (seat < 0 || peer < 0 || seat == peer) return false;
            var me = SandboxAccess.TryGetSimMajorEmpire(seat);
            if (me == null || !(FiMajorRelationsDiploExp?.GetValue(me) is Array relations) ||
                peer >= relations.Length)
                return false;
            var rel = relations.GetValue(peer);
            if (rel == null ||
                !(FiRelationLeftEmpireIndexDiploExp?.GetValue(rel) is int left) ||
                !(FiRelationRightEmpireIndexDiploExp?.GetValue(rel) is int right))
                return false;
            if (!((left == seat && right == peer) || (left == peer && right == seat)))
                return false;
            relation = rel;
            return true;
        }

        private static bool IsVisibleTileDiploExp(int seat, int tile)
        {
            var game = AISnapshots.Game;
            return game?.ExplorationMap != null && tile >= 0 && tile < game.ExplorationMap.Length &&
                game.IsPositionExploredFor(tile, seat) && game.IsPositionVisibleFor(tile, seat);
        }

        private static bool IsOwnSettlementDiploExp(int seat, ulong settlementGuid)
        {
            if (seat < 0 || settlementGuid == 0UL || TSettlementDiploExp == null || PiRefEmpireEntityDiploExp == null)
                return false;
            var me = SandboxAccess.TryGetSimMajorEmpire(seat);
            var entity = SandboxAccess.TryGetSimulationEntity(settlementGuid);
            if (me == null || entity == null || !TSettlementDiploExp.IsInstanceOfType(entity)) return false;
            var ownerRef = FiSettlementEmpireDiploExp?.GetValue(entity);
            return ownerRef != null && ReferenceEquals(me, PiRefEmpireEntityDiploExp.GetValue(ownerRef, null));
        }

        private static bool IsOwnSettlementOrArmyDiploExp(int seat, ulong entityGuid)
        {
            if (seat < 0 || entityGuid == 0UL || PiRefEmpireEntityDiploExp == null) return false;
            var me = SandboxAccess.TryGetSimMajorEmpire(seat);
            var entity = SandboxAccess.TryGetSimulationEntity(entityGuid);
            if (me == null || entity == null) return false;
            if (TSettlementDiploExp != null && TSettlementDiploExp.IsInstanceOfType(entity))
            {
                var ownerRef = FiSettlementEmpireDiploExp?.GetValue(entity);
                return ownerRef != null && ReferenceEquals(me, PiRefEmpireEntityDiploExp.GetValue(ownerRef, null));
            }
            if (TArmyDiploExp != null && TArmyDiploExp.IsInstanceOfType(entity))
            {
                var ownerRef = FiArmyEmpireDiploExp?.GetValue(entity);
                return ownerRef != null && ReferenceEquals(me, PiRefEmpireEntityDiploExp.GetValue(ownerRef, null));
            }
            return false;
        }

        private static bool TryVisibleKnownMinorArmyDiploExp(
            int seat, ulong targetArmyGuid, out object simMajor, out object simArmy)
        {
            simMajor = null;
            simArmy = null;
            if (seat < 0 || targetArmyGuid == 0UL || TArmyDiploExp == null || PiRefEmpireEntityDiploExp == null)
                return false;
            var game = AISnapshots.Game;
            var me = FindLivingMajorDiploExp(seat);
            if (game?.MinorEmpires == null || me == null) return false;

            int matchedMinor = -1;
            int visibleTile = -1;
            for (int i = 0; i < game.MinorEmpires.Length; i++)
            {
                var peer = game.MinorEmpires[i];
                if (peer == null || !peer.IsAlive || peer.Armies == null || (peer.MajorEmpireMet & me.EmpireBits) == 0)
                    continue;
                for (int j = 0; j < peer.Armies.Length; j++)
                {
                    var army = peer.Armies[j];
                    if (army == null || (ulong)army.SimulationEntityGUID != targetArmyGuid ||
                        army.EmpireIndex != peer.EmpireIndex)
                        continue;
                    if (!IsVisibleTileDiploExp(seat, army.TileIndex) ||
                        CompleteHumanStateExtractor.IsArmyInvisibleToViewer(army, seat))
                        return false;
                    matchedMinor = peer.EmpireIndex;
                    visibleTile = army.TileIndex;
                    break;
                }
                if (matchedMinor >= 0) break;
            }
            if (matchedMinor < 0) return false;

            var majorObj = SandboxAccess.TryGetSimMajorEmpire(seat);
            var armyObj = SandboxAccess.TryGetSimulationEntity(targetArmyGuid);
            if (majorObj == null || armyObj == null || !TArmyDiploExp.IsInstanceOfType(armyObj)) return false;
            if (!(FiArmyWorldPositionDiploExp?.GetValue(armyObj) is WorldPosition pos) ||
                !pos.IsWorldPositionValid() || pos.ToTileIndex() != visibleTile || !IsVisibleTileDiploExp(seat, pos.ToTileIndex()))
                return false;
            var ownerRef = FiArmyEmpireDiploExp?.GetValue(armyObj);
            var ownerObj = ownerRef != null ? PiRefEmpireEntityDiploExp.GetValue(ownerRef, null) : null;
            if (ownerObj == null || !(FiEmpireIndexDiploExp?.GetValue(ownerObj) is int ownerIdx) ||
                ownerIdx != matchedMinor)
                return false;
            simMajor = majorObj;
            simArmy = armyObj;
            return true;
        }

        private static bool IsKnownTradePartnerDiploExp(int seat, int peer)
        {
            if (seat < 0 || peer < 0 || peer == seat) return false;
            var majors = AISnapshots.Game?.MajorEmpires;
            if (majors == null) return false;
            return peer < majors.Length
                ? ReviewedEmbassyDiploExp(seat, peer) != null
                : KnownMinorDiploExp(seat, peer, out _, out _);
        }

        private static bool IsResourceVisibleToSeatDiploExp(int seat, ResourceType resourceType)
        {
            int idx = (int)resourceType;
            if (idx < 0 || idx >= (int)ResourceType.Count) return false;
            var me = FindLivingMajorDiploExp(seat);
            if (me?.Resources == null || idx >= me.Resources.Length) return false;
            var res = me.Resources[idx];
            return res.HasAppeared && res.IsDiscovered;
        }

        // IL-verified: TradeController.GetTradeFailureFlags(MajorEmpire, Empire) only writes
        // to static workingTradePath / TradePathfindContext when PathAsPathNode.Length == 0
        // or TradeRoadStatus == Destroyed. When a cached non-destroyed path exists, both
        // DepartmentOfResources.ValidateOrder* and TradeController.Get*FailureFlags execute zero writes.
        private static bool HasCachedNonDestroyedTradePathDiploExp(int seat, int peer)
        {
            var tc = FiSandboxTradeControllerDiploExp?.GetValue(null);
            if (tc == null || MiGetExternalTradeRelationDiploExp == null ||
                FiPathAsPathNodeDiploExp == null || FiPathNodeLengthDiploExp == null || PiTradeRoadStatusDiploExp == null)
                return false;
            var rel = MiGetExternalTradeRelationDiploExp.Invoke(tc, new object[] { seat, peer });
            if (rel == null) return false;
            if (!(PiTradeRoadStatusDiploExp.GetValue(rel, null) is TradeRoadStatus status) ||
                status == TradeRoadStatus.Destroyed)
                return false;
            var path = FiPathAsPathNodeDiploExp.GetValue(rel);
            return path != null && FiPathNodeLengthDiploExp.GetValue(path) is int len && len > 0;
        }

        private static bool TryReadTradePartnerSnapshotDiploExp(int seat, int peer, out ExternalTradeInfo externalInfo)
        {
            externalInfo = default(ExternalTradeInfo);
            ExternalTradeInfo captured = default(ExternalTradeInfo);
            bool found = CityRead.Locked(() =>
            {
                var tradeData = AISnapshots.Trade?.TradePerMajorEmpire;
                if (tradeData == null || seat < 0 || seat >= tradeData.Length) return false;
                return TradeBinding.TryPartner(
                    tradeData[seat].ExternalPerEmpire, seat, peer, row => row.OtherEmpireIndex, out captured);
            });
            if (!found) return false;
            externalInfo = captured;
            return true;
        }

        private static void ReadTradeSetOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderSetTradeResourceAccessCount order)
        {
            int peer = order.OtherEmpireIndex;
            if (!IsKnownTradePartnerDiploExp(seat, peer) || !IsResourceVisibleToSeatDiploExp(seat, order.ResourceType))
                return;
            var meSim = SandboxAccess.TryGetSimMajorEmpire(seat);
            if (meSim == null || !TryGetSimEmpireDiploExp(peer, out var otherSim)) return;

            if (HasCachedNonDestroyedTradePathDiploExp(seat, peer))
            {
                InvokeValidateDiploExp(rows, seat, "DepartmentOfResources", order);
                var raw = MiGetTradeFailureFlagsDiploExp?.Invoke(
                    null, new object[] { meSim, otherSim, order.ResourceType, order.Value });
                RecordMaskDiploExp(rows, "TradeController.GetTradeFailureFlags", raw);
                return;
            }

            if (!TryReadTradePartnerSnapshotDiploExp(seat, peer, out var externalInfo)) return;
            RecordMaskDiploExp(rows, "ExternalTradeInfo.TradeFailureFlags", externalInfo.TradeFailureFlags);
            if (externalInfo.TradeFailureFlags != TradeFailureFlags.None ||
                externalInfo.ResourceInfos == null || (int)order.ResourceType >= externalInfo.ResourceInfos.Length)
                return;
            var ri = externalInfo.ResourceInfos[(int)order.ResourceType];
            if (order.Value > ri.PurchasedCount)
            {
                var incRaw = MiGetIncreaseTradeFailureFlagsDiploExp?.Invoke(
                    null, new object[] { meSim, otherSim, order.ResourceType, (FixedPoint)order.Value });
                if (incRaw is TradeFailureFlags incFlags)
                {
                    RecordMaskDiploExp(rows, "TradeController.GetIncreaseTradeFailureFlags", incFlags);
                    if (incFlags == TradeFailureFlags.None && ri.IncreaseTradeFailures != TradeFailureFlags.None)
                        RecordMaskDiploExp(rows, "TradedResourceInfo.IncreaseTradeFailures", ri.IncreaseTradeFailures);
                }
            }
            else if (order.Value < ri.PurchasedCount)
            {
                var decRaw = MiGetDecreaseTradeFailureFlagsDiploExp?.Invoke(
                    null, new object[] { meSim, otherSim, order.ResourceType, (FixedPoint)order.Value });
                RecordMaskDiploExp(rows, "TradeController.GetDecreaseTradeFailureFlags", decRaw);
            }
        }

        private static void ReadTradeBuyAllOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderBuyAllTradeResourceAccesses order)
        {
            int peer = order.OtherEmpireIndex;
            if (!IsKnownTradePartnerDiploExp(seat, peer) ||
                (order.ResourceCategory != ResourceCategory.Luxury && order.ResourceCategory != ResourceCategory.Strategic) ||
                CompleteHumanStateExtractor.MarketCategoryVisible(FindLivingMajorDiploExp(seat),order.ResourceCategory)!=true)
                return;
            var meSim = SandboxAccess.TryGetSimMajorEmpire(seat);
            if (meSim == null || !TryGetSimEmpireDiploExp(peer, out var otherSim)) return;

            if (HasCachedNonDestroyedTradePathDiploExp(seat, peer))
            {
                InvokeValidateDiploExp(rows, seat, "DepartmentOfResources", order);
                var raw = MiGetBuyAllAccessesFailureFlagsDiploExp?.Invoke(
                    null, new object[] { meSim, otherSim, order.ResourceCategory });
                RecordMaskDiploExp(rows, "TradeController.GetBuyAllAccessesFailureFlags", raw);
                return;
            }

            if (!TryReadTradePartnerSnapshotDiploExp(seat, peer, out var externalInfo)) return;
            RecordMaskDiploExp(rows, "ExternalTradeInfo.TradeFailureFlags", externalInfo.TradeFailureFlags);
            if (externalInfo.TradeFailureFlags == TradeFailureFlags.None &&
                MiHasTradeCategoryAbilityDiploExp?.Invoke(
                    null, new object[] { meSim, otherSim, order.ResourceCategory }) is bool allowed)
            {
                RecordDiploExp(rows, "TradeController.HasDiplomaticAbilityToTradeResourceCategory", allowed);
            }
        }

        private static bool IsValidGrievanceActionDiploExp(DiplomaticGrievanceAction action) =>
            action == DiplomaticGrievanceAction.CreateDemand ||
            action == DiplomaticGrievanceAction.RenounceGrievance;

        private static void ReadGrievanceSingleOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderExecuteGrievanceAction order)
        {
            int peer = order.OtherEmpireIndex;
            if (order.GrievanceIndex < 0 || !IsValidGrievanceActionDiploExp(order.GrievanceAction) ||
                ReviewedEmbassyDiploExp(seat, peer) == null || !TryGetSimRelationDiploExp(seat, peer, out var rel))
                return;
            var state = FiRelationStateDiploExp?.GetValue(rel);
            if (state == null) return;

            InvokeValidateDiploExp(rows, seat, "DepartmentOfForeignAffairs", order);
            var raw = InvokeSync(MiCheckGrievanceSingleDiploExp,
                state, new object[] { order.GrievanceAction, seat, order.GrievanceIndex });
            RecordMaskDiploExp(rows, "BaseDiplomaticState.CheckPrerequisitesFor", raw);
        }

        private static void ReadGrievanceBatchOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderExecuteGrievanceActionBatch order)
        {
            int peer = order.OtherEmpireIndex;
            if (!IsValidGrievanceActionDiploExp(order.GrievanceAction) ||
                ReviewedEmbassyDiploExp(seat, peer) == null || !TryGetSimRelationDiploExp(seat, peer, out var rel))
                return;
            var state = FiRelationStateDiploExp?.GetValue(rel);
            if (state == null) return;

            InvokeValidateDiploExp(rows, seat, "DepartmentOfForeignAffairs", order);
            if (MiCheckGrievanceBatchDiploExp == null) return;
            object[] args = { order.GrievanceAction, seat, DiplomaticGrievanceActionFailureFlags.None, null };
            if (!TryInvokeSync(MiCheckGrievanceBatchDiploExp, state, args, out _)) return;
            RecordMaskDiploExp(rows, "BaseDiplomaticState.CheckPrerequisitesFor.Global", args[2]);
            if (args[3] is DiplomaticGrievanceActionFailureFlags[] perEntry && perEntry.Length > 0)
            {
                var seen = new HashSet<ulong>();
                for (int i = 0; i < perEntry.Length; i++)
                {
                    var f = perEntry[i];
                    if (f == DiplomaticGrievanceActionFailureFlags.None) continue;
                    if (seen.Add(NativeFlags.Bits(f)))
                        RecordMaskDiploExp(rows, "BaseDiplomaticState.CheckPrerequisitesFor.PerGrievance", f);
                }
            }
        }

        private static bool TryGetVerifiedOwnGiftDraftDiploExp(
            int seat, int slot, out object ancillary, out GiftProposition draft)
        {
            ancillary = null;
            draft = default(GiftProposition);
            if (seat < 0 || slot < 0 || FiSandboxDiplomaticAncillaryDiploExp == null ||
                FiGiftAllocatorDiploExp == null)
                return false;
            var anc = FiSandboxDiplomaticAncillaryDiploExp.GetValue(null);
            if (anc == null) return false;
            var gifts = FiGiftAllocatorDiploExp.GetValue(anc) as PoolAllocator<GiftProposition>;
            if (gifts == null || slot >= gifts.Capacity) return false;
            var row = gifts[slot];
            if (row.PoolAllocationIndex != slot || row.InitiatorEmpireIndex != seat ||
                row.OtherEmpireIndex < 0 || row.OtherEmpireIndex == seat ||
                row.CurrentPropositionStatus != TreatyStatus.None)
                return false;
            if (ReviewedEmbassyDiploExp(seat, row.OtherEmpireIndex) == null ||
                !TryGetSimRelationDiploExp(seat, row.OtherEmpireIndex, out _))
                return false;
            if (!DiplomacyL1Access.TryGetOwnGiftDraft(seat, row.OtherEmpireIndex, out var current) ||
                current.PoolAllocationIndex != slot) return false;
            ancillary = anc;
            draft = current;
            return true;
        }

        private static void ReadGiftFimsOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderUpdateGiftFimsInfo order)
        {
            if ((order.Currency != GiftFimsInfo.CurrencyTypes.Money &&
                 order.Currency != GiftFimsInfo.CurrencyTypes.Influence) ||
                !TryGetVerifiedOwnGiftDraftDiploExp(seat, order.GiftPropositionIndex, out var ancillary, out _))
                return;
            InvokeValidateDiploExp(rows, seat, "DepartmentOfForeignAffairs", order);
            var raw = MiGetGiftFimsFailureFlagsDiploExp?.Invoke(
                ancillary, new object[] { seat, order.Currency, order.Amount });
            RecordMaskDiploExp(rows, "DiplomaticAncillary.GetGiftFimsFailureFlags", raw);
        }

        private static void ReadGiftEntityOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderUpdateGiftInfo order)
        {
            ulong entityGuid = (ulong)order.EntityGuid;
            if (!IsOwnSettlementOrArmyDiploExp(seat, entityGuid) ||
                !TryGetVerifiedOwnGiftDraftDiploExp(seat, order.GiftPropositionIndex, out var ancillary, out var draft))
                return;
            InvokeValidateDiploExp(rows, seat, "DepartmentOfForeignAffairs", order);
            var raw = MiGetEntityGiftFailureFlagsDiploExp?.Invoke(
                ancillary, new object[] { seat, draft.OtherEmpireIndex, entityGuid });
            RecordMaskDiploExp(rows, "DiplomaticAncillary.GetEntityFailureFlags", raw);
        }

        private static void ReadPatronizeMinorOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderPatronizeMinorEmpire order)
        {
            if (!KnownMinorDiploExp(seat, order.MinorEmpireIndex, out var simMajor, out var simMinor))
                return;
            InvokeValidateDiploExp(rows, seat, "DepartmentOfForeignAffairs", order);
            if (MiFillPatronizeMinorFailuresDiploExp == null) return;
            object[] args = { simMajor, simMinor, default(SimFailureFlags) };
            MiFillPatronizeMinorFailuresDiploExp.Invoke(null, args);
            RecordMaskDiploExp(rows, "DepartmentOfForeignAffairs.FillPatronizeMinorEmpireFailures", args[2]);
        }

        private static void ReadMinorTreatyOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderEnactTreatyMinorEmpire order)
        {
            if ((int)order.Treaty < 0 || order.Treaty >= MinorTreaty.Count ||
                !KnownMinorDiploExp(seat, order.MinorEmpireIndex, out var simMajor, out var simMinor))
                return;
            InvokeValidateDiploExp(rows, seat, "DepartmentOfForeignAffairs", order);
            if (MiFillEnactMinorTreatyFailuresDiploExp == null) return;
            object[] args = { simMajor, simMinor, order.Treaty, default(SimFailureFlags) };
            if (!TryInvokeSync(MiFillEnactMinorTreatyFailuresDiploExp, null, args, out _)) return;
            RecordMaskDiploExp(rows, "DepartmentOfForeignAffairs.FillEnactMinorEmpireTreatyFailures", args[3]);
        }

        private static void ReadGiveCampOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderGiveCampToMinorFaction order)
        {
            if (!IsOwnSettlementDiploExp(seat, (ulong)order.SettlementGUID) ||
                !TryVisibleKnownMinorArmyDiploExp(seat, (ulong)order.ArmyGUID, out var simMajor, out var simArmy))
                return;
            InvokeValidateDiploExp(rows, seat, "DepartmentOfTheInterior", order);
            if (MiFillGiveCampFailuresDiploExp == null) return;
            object[] args = { simMajor, simArmy, ArmyActionFailureFlags.None };
            MiFillGiveCampFailuresDiploExp.Invoke(null, args);
            if (args[2] is ArmyActionFailureFlags flags)
                RecordArmyMasksDiploExp(rows, "ArmyActionHelper.FillGiveCampFailures", flags);
        }

        private static void ReadRentArmyOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderRentArmy order)
        {
            if (!TryVisibleKnownMinorArmyDiploExp(seat, (ulong)order.ArmyGUID, out var simMajor, out var simArmy))
                return;
            InvokeValidateDiploExp(rows, seat, "DepartmentOfDefense", order);
            if (MiFillRentArmyFailuresDiploExp == null) return;
            object[] args = { simMajor, simArmy, ArmyActionFailureFlags.None, FixedPoint.MaxValue };
            if (!TryInvokeSync(MiFillRentArmyFailuresDiploExp, null, args, out _)) return;
            if (args[2] is ArmyActionFailureFlags flags)
                RecordArmyMasksDiploExp(rows, "ArmyActionHelper.FillRentArmyFailures", flags);
        }

        private static void ReadStartCivicVoteOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderStartCivicVote order)
        {
            if (StaticString.IsNullOrEmpty(order.CivicName) || FindLivingMajorDiploExp(seat) == null)
                return;
            var ancillary = FiSandboxInternationalAncillaryDiploExp?.GetValue(null);
            if (ancillary == null) return;

            SnapshotSyncHook.TryExecuteOnSandboxSyncThread(() =>
            {
                var intl = AISnapshots.International;
                if (intl == null) return false;
                if (intl.IsCivicVoteUnlocked &&
                    intl.NextCivicVoteSessionLeaderEmpireIndex >= 0 &&
                    !KnownMajorOrSelfDiploExp(seat, intl.NextCivicVoteSessionLeaderEmpireIndex))
                    return false;
                InvokeValidateDiploExp(rows, seat, "DepartmentOfForeignAffairs", order);
                var raw = InvokeSync(MiGetStartCivicVoteFailureFlagsDiploExp,
                    ancillary, new object[] { seat, order.CivicName });
                RecordMaskDiploExp(rows, "InternationalAncillary.GetStartCivicVoteFailureFlags", raw);
                return true;
            }, out _);
        }

        private static bool IsAllowedHumanInternationalActionDiploExp(InternationalAction action)
        {
            switch (action)
            {
                case InternationalAction.VoteForCivicChoiceIndex:
                case InternationalAction.BribeForCivicVote:
                case InternationalAction.SideWithCrisisDeclarator:
                case InternationalAction.SideWithCrisisTargeted:
                case InternationalAction.BribeForCrisisVote:
                case InternationalAction.ContributeToIdeologicalConsensus:
                    return true;
                default:
                    return false;
            }
        }

        private static bool TryVerifiedKnownCrisisDiploExp(
            int seat, Amplitude.Mercury.Interop.AI.InternationalSnapshot intl, int crisisIndex)
        {
            if (intl == null || crisisIndex < 0 || intl.CrisisVoteInfos.Data == null) return false;
            int len = System.Math.Min(intl.CrisisVoteInfos.Length, intl.CrisisVoteInfos.Data.Length);
            if (crisisIndex >= len) return false;
            var crisis = intl.CrisisVoteInfos[crisisIndex];
            if (crisis.PoolAllocationIndex != crisisIndex ||
                crisis.DeclaratorEmpireIndex == crisis.TargetedEmpireIndex)
                return false;
            return KnownMajorOrSelfDiploExp(seat, crisis.DeclaratorEmpireIndex) &&
                KnownMajorOrSelfDiploExp(seat, crisis.TargetedEmpireIndex);
        }

        private static bool CanDiagnoseInternationalActionDiploExp(
            int seat, Amplitude.Mercury.Interop.AI.InternationalSnapshot intl, OrderInternationalAction order)
        {
            switch (order.InternationalAction)
            {
                case InternationalAction.VoteForCivicChoiceIndex:
                    return order.CivicChoiceIndex >= 0;
                case InternationalAction.BribeForCivicVote:
                    return ReviewedEmbassyDiploExp(seat, order.TargetedEmpireIndex) != null;
                case InternationalAction.SideWithCrisisDeclarator:
                case InternationalAction.SideWithCrisisTargeted:
                    return TryVerifiedKnownCrisisDiploExp(seat, intl, order.CrisisVoteIndex);
                case InternationalAction.BribeForCrisisVote:
                    return TryVerifiedKnownCrisisDiploExp(seat, intl, order.CrisisVoteIndex) &&
                        ReviewedEmbassyDiploExp(seat, order.TargetedEmpireIndex) != null;
                case InternationalAction.ContributeToIdeologicalConsensus:
                    return order.IdeologicalConsensusIndex >= 0 &&
                        intl.IdeologicalConsensusInfos.Data != null &&
                        order.IdeologicalConsensusIndex < System.Math.Min(
                            intl.IdeologicalConsensusInfos.Length, intl.IdeologicalConsensusInfos.Data.Length);
                default:
                    return false;
            }
        }

        private static void ReadInternationalActionOrderDiploExp(
            List<OrderValidationReading> rows, int seat, OrderInternationalAction order)
        {
            if (!IsAllowedHumanInternationalActionDiploExp(order.InternationalAction) ||
                FindLivingMajorDiploExp(seat) == null)
                return;
            var intl = AISnapshots.International;
            var ancillary = FiSandboxInternationalAncillaryDiploExp?.GetValue(null);
            if (intl == null || ancillary == null || !CanDiagnoseInternationalActionDiploExp(seat, intl, order))
                return;

            InvokeValidateDiploExp(rows, seat, "DepartmentOfForeignAffairs", order);
            var raw = MiGetInternationalActionFailureFlagsDiploExp?.Invoke(
                ancillary, new object[] { seat, order });
            RecordMaskDiploExp(rows, "InternationalAncillary.GetInternationalActionFailureFlags", raw);
        }
    }
}
