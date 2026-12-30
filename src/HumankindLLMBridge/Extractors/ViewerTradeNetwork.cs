using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AISnapshots = Amplitude.Mercury.Interop.AI.Snapshots;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AITrade = Amplitude.Mercury.Interop.AI.TradeSnapshot;

namespace HumankindLLMBridge
{
    internal static partial class CompleteHumanStateExtractor
    {
        private static class TradeRouteReflection
        {
            internal static readonly Type TSandbox = AccessTools.TypeByName("Amplitude.Mercury.Sandbox.Sandbox");
            internal static readonly Type TTradeController = AccessTools.TypeByName("Amplitude.Mercury.Simulation.TradeController");
            internal static readonly Type TBaseTradeRelation = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BaseTradeRelation");
            internal static readonly Type TExternalTradeRelation = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ExternalTradeRelation");
            internal static readonly Type TExternalTradeExchange = AccessTools.TypeByName("Amplitude.Mercury.Simulation.ExternalTradeExchange");
            internal static readonly Type TEmpire = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Empire");
            internal static readonly Type TTerritory = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Territory");
            internal static readonly Type TTerritoryPathInfo = AccessTools.TypeByName("Amplitude.Mercury.Simulation.TerritoryPathInfo");

            internal static readonly FieldInfo FiTradeController = TSandbox != null ? AccessTools.Field(TSandbox, "TradeController") : null;
            internal static readonly FieldInfo FiExternalTradeRelations = TTradeController != null ? AccessTools.Field(TTradeController, "ExternalTradeRelations") : null;
            internal static readonly FieldInfo FiBackwardAllocator = TTradeController != null ? AccessTools.Field(TTradeController, "BackwardOnlyTradeRoadAllocator") : null;
            internal static readonly MethodInfo MiGetExternalTradeRelation = TTradeController != null ? AccessTools.Method(TTradeController, "GetExternalTradeRelation", new[] { typeof(int), typeof(int) }) : null;
            internal static readonly FieldInfo FiSharedResourceDescriptor = TTradeController != null ? AccessTools.Field(TTradeController, "SharedResourceDescriptor") : null;
            internal static readonly FieldInfo FiPathAsTerritories = TBaseTradeRelation != null ? AccessTools.Field(TBaseTradeRelation, "PathAsTerritories") : null;
            internal static readonly FieldInfo FiPathAsPathNode = TBaseTradeRelation != null ? AccessTools.Field(TBaseTradeRelation, "PathAsPathNode") : null;
            internal static readonly FieldInfo FiTradeLeechRelations = TBaseTradeRelation != null ? AccessTools.Field(TBaseTradeRelation, "TradeLeechRelations") : null;
            internal static readonly FieldInfo FiTradeRoadFlags = TBaseTradeRelation != null ? AccessTools.Field(TBaseTradeRelation, "TradeRoadFlags") : null;
            internal static readonly PropertyInfo PiTradeRoadStatus = TBaseTradeRelation != null ? AccessTools.Property(TBaseTradeRelation, "TradeRoadStatus") : null;
            internal static readonly PropertyInfo PiTradeRoadInterceptedFlags = TBaseTradeRelation != null ? AccessTools.Property(TBaseTradeRelation, "TradeRoadInterceptedFlags") : null;

            internal static readonly FieldInfo FiLeftEmpireIndex = TExternalTradeRelation != null ? AccessTools.Field(TExternalTradeRelation, "LeftEmpireIndex") : null;
            internal static readonly FieldInfo FiRightEmpireIndex = TExternalTradeRelation != null ? AccessTools.Field(TExternalTradeRelation, "RightEmpireIndex") : null;
            internal static readonly FieldInfo FiLeftTradeExchange = TExternalTradeRelation != null ? AccessTools.Field(TExternalTradeRelation, "LeftTradeExchange") : null;
            internal static readonly FieldInfo FiRightTradeExchange = TExternalTradeRelation != null ? AccessTools.Field(TExternalTradeRelation, "RightTradeExchange") : null;
            internal static readonly MethodInfo MiGetExternalTradeExchange = TExternalTradeRelation != null ? AccessTools.Method(TExternalTradeRelation, "GetExternalTradeExchange", new[] { typeof(int) }) : null;

            internal static readonly FieldInfo FiExBuyerEmpire = TExternalTradeExchange != null ? AccessTools.Field(TExternalTradeExchange, "BuyerEmpire") : null;
            internal static readonly FieldInfo FiExSellerEmpire = TExternalTradeExchange != null ? AccessTools.Field(TExternalTradeExchange, "SellerEmpire") : null;
            internal static readonly FieldInfo FiExIsShortSupplied = TExternalTradeExchange != null ? AccessTools.Field(TExternalTradeExchange, "IsShortSupplied") : null;
            internal static readonly FieldInfo FiExTradeUpkeepAfterDiv = TExternalTradeExchange != null ? AccessTools.Field(TExternalTradeExchange, "TradeUpkeepAfterResourceDiversification") : null;
            internal static readonly MethodInfo MiExGetBoughtAccess = TExternalTradeExchange != null ? AccessTools.Method(TExternalTradeExchange, "GetBoughtResourceAccessCount", new[] { typeof(ResourceType) }) : null;
            internal static readonly MethodInfo MiExGetRawAccess = TExternalTradeExchange != null ? AccessTools.Method(TExternalTradeExchange, "GetRawResourceAccessCount", new[] { typeof(ResourceType) }) : null;
            internal static readonly MethodInfo MiExGetDeliveredAccess = TExternalTradeExchange != null ? AccessTools.Method(TExternalTradeExchange, "GetResourceAccessCount", new[] { typeof(ResourceType) }) : null;
            internal static readonly MethodInfo MiContainsDescriptor = TExternalTradeExchange != null ? AccessTools.Method(TExternalTradeExchange, "ContainsDescriptor", new[] { typeof(StaticString) }) : null;

            internal static readonly FieldInfo FiEmpireIndex = TEmpire != null ? AccessTools.Field(TEmpire, "Index") : null;
            internal static readonly FieldInfo FiTerritoryIndex = TTerritory != null ? AccessTools.Field(TTerritory, "Index") : null;
            internal static readonly FieldInfo FiPathInfoTerritoryIndex = TTerritoryPathInfo != null ? AccessTools.Field(TTerritoryPathInfo, "TerritoryIndex") : null;

            internal static readonly PropertyInfo PiRefExchangeEntity = FiLeftTradeExchange != null ? AccessTools.Property(FiLeftTradeExchange.FieldType, "Entity") : null;
            internal static readonly PropertyInfo PiRefEmpireEntity = FiExBuyerEmpire != null ? AccessTools.Property(FiExBuyerEmpire.FieldType, "Entity") : null;
            internal static readonly PropertyInfo PiPathTerrCount = FiPathAsTerritories != null ? AccessTools.Property(FiPathAsTerritories.FieldType, "Count") : null;
            internal static readonly PropertyInfo PiPathTerrItem = FiPathAsTerritories != null ? FiPathAsTerritories.FieldType.GetProperty("Item", new[] { typeof(int) }) : null;
            internal static readonly PropertyInfo PiLeechCount = FiTradeLeechRelations != null ? AccessTools.Property(FiTradeLeechRelations.FieldType, "Count") : null;
            internal static readonly FieldInfo FiPathNodeData = FiPathAsPathNode != null ? AccessTools.Field(FiPathAsPathNode.FieldType, "Data") : null;
            internal static readonly FieldInfo FiPathNodeLength = FiPathAsPathNode != null ? AccessTools.Field(FiPathAsPathNode.FieldType, "Length") : null;
            internal static readonly PropertyInfo PiUpkeepValue = FiExTradeUpkeepAfterDiv != null ? AccessTools.Property(FiExTradeUpkeepAfterDiv.FieldType, "Value") : null;
            internal static readonly FieldInfo FiAllocContainer = FiBackwardAllocator != null ? AccessTools.Field(FiBackwardAllocator.FieldType, "container") : null;
        }

        // The source is indexed by the viewer and territory. Do not export the unfiltered
        // world array, path, node IDs, or flows through another seat's territory.
        private static ViewerTradeNetworkDto ReadViewerTradeNetwork(
            EmpireCompleteHumanView view, AIEmpire me, AITrade trade)
        {
            var internalRows = trade.InternalTradePerTerritory;
            var externalRows = trade.TradePerMajorEmpire[me.EmpireIndex].ExternalTradeFlowPerTerritory;
            if ((internalRows == null && externalRows == null) || view.Meta.EmpireIndex != me.EmpireIndex)
                return null;
            var network = new ViewerTradeNetworkDto { ViewerEmpireIndex = me.EmpireIndex };
            foreach (var territory in view.Map.ExploredTerritories)
            {
                if (territory == null || territory.OwnerEmpireIndex != me.EmpireIndex) continue;
                int index = territory.TerritoryIndex;
                if (index < 0) continue;
                var row = new TradeTerritoryDto { TerritoryIndex = index };
                if (externalRows != null && index < externalRows.Length)
                {
                    row.Imports = externalRows[index].NumberOfImports;
                    row.Exports = externalRows[index].NumberOfExports;
                }
                if (internalRows != null && index < internalRows.Length)
                {
                    row.InternalRoadStatus = internalRows[index].RoadStatus.ToString();
                    var counts = internalRows[index].ResourceAccesses;
                    if (counts != null && me.Resources != null)
                    {
                        row.HasAccessLedger = true;
                        for (int i = 0; i < counts.Length && i < me.Resources.Length; ++i)
                        {
                            var resource = me.Resources[i];
                            if (counts[i] <= 0 || !resource.HasAppeared || !resource.IsDiscovered ||
                                StaticString.IsNullOrEmpty(resource.Name)) continue;
                            string name=resource.Name.ToString();
                            if (ResourceAliases.MapName(name)!=((ResourceType)i).ToString()) continue;
                            row.Resources.Add(new InternalResourceAccessDto
                            {
                                ResourceName = name,
                                Accesses = counts[i]
                            });
                        }
                    }
                }
                if (row.InternalRoadStatus != null || row.Imports >= 0 || row.Exports >= 0)
                    network.OwnTerritories.Add(row);
            }
            PopulateViewerActiveTradeRoutes(view, me, trade.TradePerMajorEmpire[me.EmpireIndex].ExternalPerEmpire, network);
            return network;
        }

        private static bool? ReadExchangeHasSharedDescriptor(object exchange)
        {
            if (exchange == null || TradeRouteReflection.FiSharedResourceDescriptor == null ||
                TradeRouteReflection.MiContainsDescriptor == null)
                return null;
            try
            {
                object desc = TradeRouteReflection.FiSharedResourceDescriptor.GetValue(null);
                if (!(desc is StaticString sharedDesc) || StaticString.IsNullOrEmpty(sharedDesc))
                    return null;
                return TradeRouteReflection.MiContainsDescriptor.Invoke(exchange, new object[] { sharedDesc }) is bool has
                    ? (bool?)has
                    : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        // Seat-bound L1 read for the viewer's buyer-side ExternalTradeExchange with a specific
        // major partner. Never reads desktop cursor state and never fabricates zero on missing relations.
        internal static bool TryReadViewerExchangeDelivery(
            int viewer, int partner, ResourceType rt,
            out decimal? deliveredExact, out bool? isShared, out string roadStatus)
        {
            deliveredExact = null;
            isShared = null;
            roadStatus = null;
            if (viewer < 0 || partner < 0 || viewer == partner ||
                TradeRouteReflection.FiTradeController == null ||
                TradeRouteReflection.MiGetExternalTradeRelation == null ||
                TradeRouteReflection.MiGetExternalTradeExchange == null ||
                TradeRouteReflection.FiLeftEmpireIndex == null ||
                TradeRouteReflection.FiRightEmpireIndex == null ||
                TradeRouteReflection.FiExBuyerEmpire == null ||
                TradeRouteReflection.FiExSellerEmpire == null ||
                TradeRouteReflection.PiRefEmpireEntity == null)
                return false;
            try
            {
                object simBuyer = SandboxAccess.TryGetSimMajorEmpire(viewer);
                object simSeller = SandboxAccess.TryGetSimEmpire(partner);
                if (simBuyer == null || simSeller == null || ReferenceEquals(simBuyer, simSeller))
                    return false;

                object tradeController = TradeRouteReflection.FiTradeController.GetValue(null);
                if (tradeController == null) return false;

                object relation = TradeRouteReflection.MiGetExternalTradeRelation.Invoke(
                    tradeController, new object[] { viewer, partner });
                if (relation == null) return false;

                if (!(TradeRouteReflection.FiLeftEmpireIndex.GetValue(relation) is int left) ||
                    !(TradeRouteReflection.FiRightEmpireIndex.GetValue(relation) is int right) ||
                    !((left == viewer && right == partner) || (right == viewer && left == partner)))
                    return false;

                string status = TradeRouteReflection.PiTradeRoadStatus?.GetValue(relation, null)?.ToString();
                object exchange = TradeRouteReflection.MiGetExternalTradeExchange.Invoke(
                    relation, new object[] { viewer });
                if (exchange == null) return false;

                object buyerRef = TradeRouteReflection.FiExBuyerEmpire.GetValue(exchange);
                object sellerRef = TradeRouteReflection.FiExSellerEmpire.GetValue(exchange);
                object buyerObj = buyerRef != null ? TradeRouteReflection.PiRefEmpireEntity.GetValue(buyerRef, null) : null;
                object sellerObj = sellerRef != null ? TradeRouteReflection.PiRefEmpireEntity.GetValue(sellerRef, null) : null;
                if (!ReferenceEquals(simBuyer, buyerObj) || !ReferenceEquals(simSeller, sellerObj))
                    return false;

                roadStatus = status;
                isShared = ReadExchangeHasSharedDescriptor(exchange);
                decimal? rawDelivered = SanitizeDeliveredAccessForRoadStatus(
                    ReadExchangeResourceCount(exchange, TradeRouteReflection.MiExGetDeliveredAccess, rt), status);
                deliveredExact = rawDelivered;
                return roadStatus != null || isShared.HasValue || deliveredExact.HasValue;
            }
            catch (Exception)
            {
                deliveredExact = null;
                isShared = null;
                roadStatus = null;
                return false;
            }
        }

        // Seat-safe L1 TradeController / BaseTradeRelation extraction (zero implicit local-seat reads,
        // zero UI-snapshot dependency so ZeroRender stays complete). Only routes involving the
        // viewer are emitted; unmet peer indices are masked as -1; transit hops are strictly
        // split into viewer-explored territory IDs and an opaque unexplored hop count.
        private static void PopulateViewerActiveTradeRoutes(
            EmpireCompleteHumanView view, AIEmpire me, ExternalTradeInfo[] myExternalTrades, ViewerTradeNetworkDto network)
        {
            if (view?.Meta == null || me == null || network == null || me.Resources == null ||
                view.Meta.EmpireIndex != me.EmpireIndex || me.EmpireIndex < 0)
                return;
            try
            {
                object tradeController = TradeRouteReflection.FiTradeController?.GetValue(null);
                if (tradeController == null) return;

                int viewer = me.EmpireIndex;
                var exploredTerritories = new HashSet<int>();
                if (view.Map?.ExploredTerritories != null)
                {
                    for (int t = 0; t < view.Map.ExploredTerritories.Count; t++)
                    {
                        var terr = view.Map.ExploredTerritories[t];
                        if (terr != null && terr.TerritoryIndex >= 0)
                            exploredTerritories.Add(terr.TerritoryIndex);
                    }
                }

                var knownMinors = new HashSet<int>();
                var gameSnap = AISnapshots.Game;
                if (gameSnap?.MinorEmpires != null)
                {
                    for (int m = 0; m < gameSnap.MinorEmpires.Length; m++)
                    {
                        var minor = gameSnap.MinorEmpires[m];
                        if (minor != null && minor.IsAlive && minor.EmpireIndex >= view.Meta.NumberOfMajorEmpires &&
                            (minor.MajorEmpireMet & me.EmpireBits) != 0)
                            knownMinors.Add(minor.EmpireIndex);
                    }
                }

                if (TradeRouteReflection.FiExternalTradeRelations?.GetValue(tradeController) is Array relations)
                {
                    for (int i = 0; i < relations.Length; i++)
                    {
                        object relation = relations.GetValue(i);
                        if (relation == null) continue;
                        if (!(TradeRouteReflection.FiLeftEmpireIndex?.GetValue(relation) is int leftIdx) ||
                            !(TradeRouteReflection.FiRightEmpireIndex?.GetValue(relation) is int rightIdx))
                            continue;
                        if (leftIdx != viewer && rightIdx != viewer) continue;

                        string roadStatus = TradeRouteReflection.PiTradeRoadStatus?.GetValue(relation, null)?.ToString();
                        string roadFlags = TradeRouteReflection.FiTradeRoadFlags?.GetValue(relation)?.ToString();
                        bool? isIntercepted = ReadInterceptedFlag(relation);
                        bool? isLeeched = ReadIsLeeched(relation);
                        List<int> exploredHops;
                        int? unexploredCount;
                        ReadExploredTransitPath(relation, exploredTerritories, out exploredHops, out unexploredCount);

                        ReadExchangeRoutes(view, me, myExternalTrades, relation, TradeRouteReflection.FiLeftTradeExchange,
                            viewer, knownMinors, roadStatus, roadFlags, isIntercepted, isLeeched, exploredHops, unexploredCount, network.ActiveTradeRoutes);
                        ReadExchangeRoutes(view, me, myExternalTrades, relation, TradeRouteReflection.FiRightTradeExchange,
                            viewer, knownMinors, roadStatus, roadFlags, isIntercepted, isLeeched, exploredHops, unexploredCount, network.ActiveTradeRoutes);
                    }
                }

                if (network.ActiveTradeRoutes.Count == 0)
                    ReadLegacyTradeRoadInfoRoutes(view, me, tradeController, viewer, knownMinors, network.ActiveTradeRoutes);
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                // Fail-closed: never corrupt own-territory trade rows if sandbox is tearing down.
            }
        }

        private static int? MaskRouteEmpireIndex(TurnMetaAndVictoryState meta, HashSet<int> knownMinors, int viewer, int idx)
        {
            if (idx < 0) return null;
            if (idx == viewer) return idx;
            if (idx < meta.NumberOfMajorEmpires)
                return DiplomaticViewerRules.KnowsMajor(meta, idx) ? (int?)idx : null;
            return knownMinors != null && knownMinors.Contains(idx) ? (int?)idx : null;
        }

        private static bool? ReadInterceptedFlag(object relation)
        {
            object raw = TradeRouteReflection.PiTradeRoadInterceptedFlags?.GetValue(relation, null);
            if (raw == null) return null;
            try { return Convert.ToInt32(raw) != 0; }
            catch { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static bool? ReadIsLeeched(object relation)
        {
            object leeches = TradeRouteReflection.FiTradeLeechRelations?.GetValue(relation);
            if (leeches == null || TradeRouteReflection.PiLeechCount == null) return null;
            return TradeRouteReflection.PiLeechCount.GetValue(leeches, null) is int count ? (bool?)(count > 0) : null;
        }

        private static void ReadExploredTransitPath(
            object relation, HashSet<int> exploredTerritories, out List<int> exploredHops, out int? unexploredCount)
        {
            exploredHops = new List<int>();
            unexploredCount = null;
            var seen = new HashSet<int>();
            int hidden = 0;
            bool readable = false;

            object terrCol = TradeRouteReflection.FiPathAsTerritories?.GetValue(relation);
            if (terrCol != null && TradeRouteReflection.PiPathTerrCount != null &&
                TradeRouteReflection.PiPathTerrItem != null && TradeRouteReflection.FiTerritoryIndex != null &&
                TradeRouteReflection.PiPathTerrCount.GetValue(terrCol, null) is int count && count >= 0)
            {
                readable = true;
                for (int i = 0; i < count; i++)
                {
                    object terr = TradeRouteReflection.PiPathTerrItem.GetValue(terrCol, new object[] { i });
                    if (terr == null || !(TradeRouteReflection.FiTerritoryIndex.GetValue(terr) is int tid) || tid < 0)
                        continue;
                    if (!seen.Add(tid)) continue;
                    if (exploredTerritories.Contains(tid)) exploredHops.Add(tid);
                    else hidden++;
                }
            }

            if (seen.Count == 0 && TradeRouteReflection.FiPathAsPathNode != null &&
                TradeRouteReflection.FiPathNodeData != null && TradeRouteReflection.FiPathNodeLength != null &&
                TradeRouteReflection.FiPathInfoTerritoryIndex != null)
            {
                object pathNodes = TradeRouteReflection.FiPathAsPathNode.GetValue(relation);
                if (pathNodes != null &&
                    TradeRouteReflection.FiPathNodeLength.GetValue(pathNodes) is int len && len >= 0 &&
                    TradeRouteReflection.FiPathNodeData.GetValue(pathNodes) is Array data)
                {
                    readable = true;
                    int limit = Math.Min(len, data.Length);
                    for (int i = 0; i < limit; i++)
                    {
                        object node = data.GetValue(i);
                        if (node == null) continue;
                        object rawTid = TradeRouteReflection.FiPathInfoTerritoryIndex.GetValue(node);
                        int tid = rawTid is short s ? (int)s : (rawTid is int iv ? iv : -1);
                        if (tid < 0 || !seen.Add(tid)) continue;
                        if (exploredTerritories.Contains(tid)) exploredHops.Add(tid);
                        else hidden++;
                    }
                }
            }

            if (readable) unexploredCount = hidden;
        }

        private static void ReadExchangeRoutes(
            EmpireCompleteHumanView view, AIEmpire me, ExternalTradeInfo[] myExternalTrades, object relation, FieldInfo fiExchangeRef,
            int viewer, HashSet<int> knownMinors, string roadStatus, string roadFlags, bool? isIntercepted, bool? isLeeched,
            List<int> exploredHops, int? unexploredCount, List<TradeRouteDetailDto> output)
        {
            if (fiExchangeRef == null || TradeRouteReflection.PiRefExchangeEntity == null ||
                TradeRouteReflection.PiRefEmpireEntity == null || TradeRouteReflection.FiEmpireIndex == null)
                return;
            object exRef = fiExchangeRef.GetValue(relation);
            object exchange = exRef != null ? TradeRouteReflection.PiRefExchangeEntity.GetValue(exRef, null) : null;
            if (exchange == null) return;

            object buyerRef = TradeRouteReflection.FiExBuyerEmpire?.GetValue(exchange);
            object sellerRef = TradeRouteReflection.FiExSellerEmpire?.GetValue(exchange);
            object buyerObj = buyerRef != null ? TradeRouteReflection.PiRefEmpireEntity.GetValue(buyerRef, null) : null;
            object sellerObj = sellerRef != null ? TradeRouteReflection.PiRefEmpireEntity.GetValue(sellerRef, null) : null;
            if (buyerObj == null || sellerObj == null) return;
            if (!(TradeRouteReflection.FiEmpireIndex.GetValue(buyerObj) is int buyerIdx) ||
                !(TradeRouteReflection.FiEmpireIndex.GetValue(sellerObj) is int sellerIdx))
                return;
            if (buyerIdx != viewer && sellerIdx != viewer) return;

            int? maskedOriginOpt = MaskRouteEmpireIndex(view.Meta, knownMinors, viewer, sellerIdx);
            int? maskedDestOpt = MaskRouteEmpireIndex(view.Meta, knownMinors, viewer, buyerIdx);
            int maskedOrigin = maskedOriginOpt.HasValue ? maskedOriginOpt.Value : -1;
            int maskedDest = maskedDestOpt.HasValue ? maskedDestOpt.Value : -1;
            bool? isShortSupplied = TradeRouteReflection.FiExIsShortSupplied?.GetValue(exchange) is bool ss ? (bool?)ss : null;
            bool? isSharedResource = ReadExchangeHasSharedDescriptor(exchange);
            ExternalTradeInfo partnerTradeInfo = default;
            bool knownSeller = sellerIdx >= 0 &&
                (DiplomaticViewerRules.KnowsMajor(view.Meta, sellerIdx) ||
                 (knownMinors != null && knownMinors.Contains(sellerIdx)));
            bool hasPartnerOffer = buyerIdx == viewer && knownSeller &&
                TradeBinding.TryPartner(myExternalTrades, viewer, sellerIdx, r => r.OtherEmpireIndex, out partnerTradeInfo) &&
                TradeBinding.VisibleInMarket((ulong)partnerTradeInfo.TradeFailureFlags, MarketVisibility.Read());
            decimal? linkUpkeepExact = null;
            if (buyerIdx == viewer && TradeRouteReflection.FiExTradeUpkeepAfterDiv != null && TradeRouteReflection.PiUpkeepValue != null)
            {
                object upkeepProp = TradeRouteReflection.FiExTradeUpkeepAfterDiv.GetValue(exchange);
                if (upkeepProp != null && TradeRouteReflection.PiUpkeepValue.GetValue(upkeepProp, null) is FixedPoint upkeepFp)
                    linkUpkeepExact = NativeValue.ExactPrice(upkeepFp);
            }

            int maxSlots = Math.Min((int)ResourceType.Count, me.Resources.Length);
            for (int slot = 0; slot < maxSlots; slot++)
            {
                var res = me.Resources[slot];
                if (!res.HasAppeared || !res.IsDiscovered || StaticString.IsNullOrEmpty(res.Name)) continue;
                string defName = res.Name.ToString();
                var rt = (ResourceType)slot;
                string mapKey = rt.ToString();
                if (ResourceAliases.MapName(defName) != mapKey) continue;

                decimal? boughtExact = ReadExchangeResourceCount(exchange, TradeRouteReflection.MiExGetBoughtAccess, rt);
                decimal? rawExact = ReadExchangeResourceCount(exchange, TradeRouteReflection.MiExGetRawAccess, rt);
                bool suspendedSharedOffer = isSharedResource == true &&
                    string.Equals(roadStatus, "Suspended", StringComparison.Ordinal) &&
                    hasPartnerOffer && partnerTradeInfo.ResourceInfos != null &&
                    slot < partnerTradeInfo.ResourceInfos.Length &&
                    (partnerTradeInfo.ResourceInfos[slot].SharedCount > 0 ||
                     partnerTradeInfo.ResourceInfos[slot].AvailableCount > 0);
                // Shared access can create an active or suspended route even when the buyer holds zero licenses.
                if (!(boughtExact > 0m || rawExact > 0m || suspendedSharedOffer)) continue;

                decimal? deliveredExact = SanitizeDeliveredAccessForRoadStatus(
                    ReadExchangeResourceCount(exchange, TradeRouteReflection.MiExGetDeliveredAccess, rt), roadStatus);
                // A live link is not a transaction. The viewer's current price is bound
                // below the market projection. Never evaluate a foreign buyer's terms.
                output.Add(new TradeRouteDetailDto
                {
                    OriginEmpireIndex = maskedOrigin,
                    DestinationEmpireIndex = maskedDest,
                    DepositOwnerIndex = maskedOrigin,
                    ResourceType = mapKey,
                    ResourceName = defName,
                    TradedAccessCount = TradeBinding.LicenseCount(boughtExact),
                    DeliveredAccessCount = deliveredExact,
                    LinkUpkeepExact = linkUpkeepExact,
                    PartnerLinkUpkeepExact = linkUpkeepExact,
                    IsForwardTrade = null,
                    TradeRoadStatus = roadStatus,
                    TradeRoadFlags = roadFlags,
                    IsLeeched = isLeeched,
                    IsPathIntercepted = isIntercepted,
                    IsShortSupplied = isShortSupplied,
                    IsSharedResource = isSharedResource,
                    ExploredTransitTerritoryIndices = new List<int>(exploredHops),
                    UnexploredTransitHopsCount = unexploredCount
                });
            }
        }

        private static decimal? SanitizeDeliveredAccessForRoadStatus(decimal? deliveredExact, string roadStatus)
        {
            if (deliveredExact.HasValue &&
                (string.Equals(roadStatus, "Suspended", StringComparison.Ordinal) ||
                 string.Equals(roadStatus, "Destroyed", StringComparison.Ordinal) ||
                 string.Equals(roadStatus, "None", StringComparison.Ordinal)) &&
                deliveredExact.Value != 0m)
                return null;
            return deliveredExact;
        }

        private static decimal? ReadExchangeResourceCount(object exchange, MethodInfo method, ResourceType rt)
        {
            if (exchange == null || method == null) return null;
            try
            {
                return method.Invoke(exchange, new object[] { rt }) is FixedPoint fp ? NativeValue.ExactPrice(fp) : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        private static void ReadLegacyTradeRoadInfoRoutes(
            EmpireCompleteHumanView view, AIEmpire me, object tradeController, int viewer,
            HashSet<int> knownMinors, List<TradeRouteDetailDto> output)
        {
            object allocator = TradeRouteReflection.FiBackwardAllocator?.GetValue(tradeController);
            if (allocator == null || TradeRouteReflection.FiAllocContainer == null) return;
            var container = TradeRouteReflection.FiAllocContainer.GetValue(allocator) as TradeRoadInfo[];
            if (container == null) return;

            for (int slot = 0; slot < container.Length; slot++)
            {
                var info = container[slot];
                if (info.PoolAllocationIndex != slot || info.TradeRoadStatus == TradeRoadStatus.None) continue;
                if (info.OriginEmpireIndex != viewer && info.DestinationEmpireIndex != viewer && info.DepositOwnerIndex != viewer)
                    continue;
                int rtIndex = (int)info.TradedResource;
                if (rtIndex < 0 || rtIndex >= me.Resources.Length) continue;
                var res = me.Resources[rtIndex];
                if (!res.HasAppeared || !res.IsDiscovered || StaticString.IsNullOrEmpty(res.Name)) continue;
                string defName = res.Name.ToString();
                string mapKey = info.TradedResource.ToString();
                if (ResourceAliases.MapName(defName) != mapKey) continue;

                int? originOpt = MaskRouteEmpireIndex(view.Meta, knownMinors, viewer, info.OriginEmpireIndex);
                int? destOpt = MaskRouteEmpireIndex(view.Meta, knownMinors, viewer, info.DestinationEmpireIndex);
                int? depositOwnerOpt = MaskRouteEmpireIndex(view.Meta, knownMinors, viewer, info.DepositOwnerIndex);
                output.Add(new TradeRouteDetailDto
                {
                    OriginEmpireIndex = originOpt.HasValue ? originOpt.Value : -1,
                    DestinationEmpireIndex = destOpt.HasValue ? destOpt.Value : -1,
                    DepositOwnerIndex = depositOwnerOpt.HasValue ? depositOwnerOpt.Value : -1,
                    ResourceType = mapKey,
                    ResourceName = defName,
                    IsForwardTrade = info.IsForwardTrade,
                    TradeRoadStatus = info.TradeRoadStatus.ToString(),
                    TradeRoadFlags = info.Flags.ToString()
                });
            }
        }

        private static void AddViewerInvestmentTiers(MinorFactionRelationDto minor,
            string currency, MinorPatronageInvestmentInfo[] source)
        {
            if (source == null) return;
            foreach (var level in new[] { PatronageDefinition.PatronageInvestment.Low,
                PatronageDefinition.PatronageInvestment.Medium, PatronageDefinition.PatronageInvestment.High })
            {
                int slot = (int)level;
                if (slot < 0 || slot >= source.Length) continue;
                minor.InvestmentTiers.Add(new MinorInvestmentTierDto
                {
                    Currency = currency,
                    Tier = level.ToString(),
                    Cost=NativeValue.Price(source[slot].Cost),
                    CostExact=NativeValue.ExactPrice(source[slot].Cost),
                    PatronageGain=NativeValue.Number(source[slot].PatronageGain),
                    PatronageGainExact=NativeValue.Exact(source[slot].PatronageGain)
                });
            }
        }
    }

    internal static class ViewerTradeNetwork
    {
        internal static bool TryReadViewerExchangeDelivery(
            int viewer, int partner, ResourceType rt,
            out decimal? deliveredExact, out bool? isShared, out string roadStatus) =>
            CompleteHumanStateExtractor.TryReadViewerExchangeDelivery(
                viewer, partner, rt, out deliveredExact, out isShared, out roadStatus);
    }
}
