using System;
using System.Reflection;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;

namespace HumankindLLMBridge
{
    internal static partial class SandboxAccess
    {
        private static class ResourceTooltip
        {
            private static readonly Type DeptResourcesType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DepartmentOfResources");
            internal static readonly MethodInfo Evaluate = FiSimulationEvaluator == null ? null :
                AccessTools.Method(FiSimulationEvaluator.FieldType, "Evaluate", new[] { typeof(RequestResourceAccessBreakdown) });
            internal static readonly FieldInfo FiDeptResources = EmpireSimType == null ? null :
                AccessTools.Field(EmpireSimType, "DepartmentOfResources");
            internal static readonly MethodInfo MiUnlockedBonus = DeptResourcesType == null ? null :
                AccessTools.Method(DeptResourcesType, "GetResourceAccessFromUnlockedBonus", new[] { typeof(ResourceType) });
            internal static readonly MethodInfo MiGameDifficulty = DeptResourcesType == null ? null :
                AccessTools.Method(DeptResourcesType, "GetResourceAccessFromGameDifficulty", new[] { typeof(ResourceType) });
        }

        private static decimal? ReadDepartmentResourceBonus(object deptResources, MethodInfo getter, ResourceType resource)
        {
            if (deptResources == null || getter == null) return null;
            try
            {
                return getter.Invoke(deptResources, new object[] { resource }) is FixedPoint fp
                    ? NativeValue.ExactPrice(fp)
                    : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }

        public static void ReadResourceReceipts(EmpireCompleteHumanView view, int viewer)
        {
            if (viewer < 0 || view?.Meta?.EmpireIndex != viewer || view.Economy?.Resources == null ||
                !view.Meta.IsAlive || view.Diplomacy?.MajorRelations == null) return;
            foreach (var row in view.Economy.Resources)
                row.Receipt = ResourceReceipt(view, viewer, row);
        }

        // Snapshot captures already hold the simulation read scope. Use the native read-only
        // breakdown on a fresh request, without posting asynchronous work or sharing outputs.
        // No alternate empire can be requested, and no third-party identities from the tooltip are copied.
        private static ResourceReceiptDto ResourceReceipt(EmpireCompleteHumanView view, int viewer, EmpireResourceStateDto row)
        {
            if (viewer < 0 || view.Meta.EmpireIndex != viewer || row == null || row.HaveGodAccess!=false ||
                !row.IsDiscovered || !row.HasAppeared || row.TotalAccessCount<0 ||
                !SandboxTooltipEvaluators.TryResolveResourceType(row, out var resource)) return null;
            try
            {
                var evaluator = FiSimulationEvaluator?.GetValue(null);
                var simMe = TryGetSimMajorEmpire(viewer);
                if (evaluator == null || ResourceTooltip.Evaluate == null || simMe == null)
                    return null;
                var request = new RequestResourceAccessBreakdown { EmpireIndex = viewer, ResourceType = resource };
                ResourceTooltip.Evaluate.Invoke(evaluator, new object[] { request });
                var result = request.Output;
                if (result.NumberOfAccessesFromCheats != 0) return null;
                object deptResources = ResourceTooltip.FiDeptResources?.GetValue(simMe);
                var receipt = new ResourceReceiptDto {
                    Cities = result.InternalTradeAccesses.OverallCityResourceAccessCount,
                    Outposts = result.InternalTradeAccesses.OverallOutpostResourceAccessCount,
                    Foreign = result.ExternalTradeAccesses.OverallReceivedResourceAccessCount,
                    Spy = result.NumberOfAccessesFromSpy,
                    Leech = result.NumberOfAccessFromLeech,
                    UnlockedBonusAccess = ReadDepartmentResourceBonus(deptResources, ResourceTooltip.MiUnlockedBonus, resource),
                    GameDifficultyAccess = ReadDepartmentResourceBonus(deptResources, ResourceTooltip.MiGameDifficulty, resource),
                    AccessesFromCities = OwnSources(view, result.InternalTradeAccesses.AccessesFromCities),
                    AccessesFromOutposts = OwnSources(view, result.InternalTradeAccesses.AccessesFromOutposts)
                };
                if (!receipt.Fits(row.TotalAccessCount)) return null;
                ReadTradeSources(view, viewer, row, resource, result);
                return receipt;
            }
            catch (Exception)
            {
                CaptureDiagnostics.Unavailable();
                // Unsupported versions and a session being torn down leave the receipt unavailable.
                return null;
            }
        }

        private static List<SettlementResourceSourceDto> OwnSources(EmpireCompleteHumanView view,
            ListOfStruct<ResourceAccessBreakdownEvaluation.SettlementSource> rows)
        {
            if (rows == null || view.Settlements == null) return null;
            var result = new List<SettlementResourceSourceDto>();
            for (int i = 0; i < rows.Length; i++)
            {
                var source = rows.Data[i];
                ulong id = source.SettlementGuid;
                if (id == 0 || !view.Settlements.Exists(s => s != null && s.SettlementGuid == id)) continue;
                result.Add(new SettlementResourceSourceDto { SettlementGuid = id, Value = source.Value,
                    Frozen = source.Frozen, LeechedResources = source.LeechedResources });
            }
            return result;
        }

        private static List<TradeResourceSourceDto> SupplierRows(int peer,
            ListOfStruct<ResourceAccessBreakdownEvaluation.ExternalTradeSource> rows)
        {
            if (rows == null) return null;
            var result = new List<TradeResourceSourceDto>();
            for (int i = 0; i < rows.Length; i++)
            {
                var source = rows.Data[i];
                if (source.EmpireIndex != peer) continue;
                result.Add(new TradeResourceSourceDto { Value = source.Value,
                    ShortSupply = source.ShortSupply, LeechedResources = source.LeechedResources });
            }
            return result;
        }

        private static bool? ResolvePartnerSharedDescriptor(List<TradedResourceOfferDto> offers)
        {
            if (offers == null) return null;
            bool? agreed = null;
            for (int i = 0; i < offers.Count; i++)
            {
                var offer = offers[i];
                if (offer == null) continue;
                bool touched = offer.IsSharedExchange.HasValue || offer.ExchangeRoadStatus != null ||
                    offer.NativeDeliveredAccessCount.HasValue;
                if (!touched) continue;
                if (!offer.IsSharedExchange.HasValue) return null;
                if (!agreed.HasValue) agreed = offer.IsSharedExchange.Value;
                else if (agreed.Value != offer.IsSharedExchange.Value) return null;
            }
            return agreed;
        }

        private static void ReadPartnerTradeSource(int viewer, int partnerIndex, TradePartnerStateDto trade,
            EmpireResourceStateDto row, ResourceType resource, string type, ResourceAccessBreakdownEvaluation result)
        {
            if (trade?.Offers == null) return;
            TradedResourceOfferDto match = null;
            bool duplicated = false;
            foreach (var offer in trade.Offers)
            {
                if (offer == null || offer.ResourceName != row.Name || offer.ResourceType != type) continue;
                if (match != null) { duplicated = true; break; }
                match = offer;
            }
            if (match == null || duplicated) return;
            match.ValidAccesses = SupplierRows(partnerIndex, result.ExternalTradeAccesses.ValidAccesses);
            match.FrozenAccesses = SupplierRows(partnerIndex, result.ExternalTradeAccesses.FrozenAccesses);
            if (!ViewerTradeNetwork.TryReadViewerExchangeDelivery(
                viewer, partnerIndex, resource, out var delivered, out var isShared, out var roadStatus))
                return;
            if (isShared == false && match.SharedCount != 0)
                isShared = null;
            if (delivered.HasValue && delivered.Value != 0m &&
                match.FrozenAccesses != null && match.FrozenAccesses.Count > 0 &&
                (match.ValidAccesses == null || match.ValidAccesses.Count == 0))
                delivered = null;
            match.NativeDeliveredAccessCount = delivered;
            match.IsSharedExchange = isShared;
            match.ExchangeRoadStatus = roadStatus;
            trade.HasSharedResourcesDescriptor = ResolvePartnerSharedDescriptor(trade.Offers);
        }

        private static void ReadTradeSources(EmpireCompleteHumanView view, int viewer, EmpireResourceStateDto row,
            ResourceType resource, ResourceAccessBreakdownEvaluation result)
        {
            string type = resource.ToString();
            int resourceMatches = 0;
            foreach (var r in view.Economy.Resources)
                if (r != null && r.Name == row.Name && r.MapResourceName == type) resourceMatches++;
            if (resourceMatches != 1) return;

            var seenPeers = new HashSet<int>();
            foreach (var p in view.Diplomacy.MajorRelations)
                if (p != null && !seenPeers.Add(p.OtherEmpireIndex)) return;
            if (view.Diplomacy.KnownMinorFactions != null)
            {
                foreach (var m in view.Diplomacy.KnownMinorFactions)
                    if (m != null && !seenPeers.Add(m.MinorEmpireIndex)) return;
            }

            foreach (var peer in view.Diplomacy.MajorRelations)
            {
                var trade = peer?.ExternalTrade;
                if (trade?.Offers == null || peer.OtherEmpireIndex == viewer ||
                    !DiplomaticViewerRules.KnowsMajor(view.Meta, peer.OtherEmpireIndex)) continue;
                ReadPartnerTradeSource(viewer, peer.OtherEmpireIndex, trade, row, resource, type, result);
            }

            if (view.Diplomacy.KnownMinorFactions != null)
            {
                foreach (var minor in view.Diplomacy.KnownMinorFactions)
                {
                    var trade = minor?.ExternalTrade;
                    if (trade?.Offers == null || minor.MinorEmpireIndex == viewer ||
                        !DiplomaticViewerRules.KnowsMinor(view, minor.MinorEmpireIndex)) continue;
                    ReadPartnerTradeSource(viewer, minor.MinorEmpireIndex, trade, row, resource, type, result);
                }
            }
        }
    }
}
