using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Framework.Simulation;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using HarmonyLib;
using HumankindArena.Contracts;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Viewer-scoped L1 pollution ladder, native next-threshold ETA, and own-territory live pollution
    /// extraction mirroring <c>GlobalPollutionTooltipBrick.BindNextPollutionThreshold</c> and
    /// <c>PollutionManager.GetSettlementPollutionInformation</c>. Strictly pure read-only; own settlements only.
    /// </summary>
    internal static partial class LateSocietyEconomyExtractor
    {
        private struct OwnTerritoryLivePollution
        {
            internal decimal? LivePollutionNetExact;
            internal int? LivePollutionLevel;
            internal string LivePollutionStatus;
            internal decimal? NextTerritoryPollutionThresholdExact;
        }

        private static readonly MethodInfo MiPmGetSettlementPollutionInfo =
            (TPollutionManager != null && TSettlement != null)
                ? AccessTools.Method(
                    TPollutionManager,
                    "GetSettlementPollutionInformation",
                    new[] { TSettlement, typeof(SettlementPollutionInfo).MakeByRefType() })
                : null;

        private static void PopulateAtmosphereLadderAndEta(
            ClimateAndTimelineDto c,
            PollutionDefinition pDef,
            bool hasWorldSize,
            FixedPoint worldSizeFp,
            bool hasStock,
            FixedPoint stockFp,
            bool hasTotalNet,
            FixedPoint totalNetFp,
            ref bool any)
        {
            if (c == null || pDef == null) return;
            try
            {
                PollutionDefinition.PollutionLevel[] tiers = pDef.AtmospherePollution;
                int currentLevel = c.AtmospherePollutionLevel.HasValue ? c.AtmospherePollutionLevel.Value : -1;

                // Resolve current atmosphere pollution level localized title & status (matching GlobalPollutionTooltipBrick).
                StaticString currentUiKey = StaticString.Empty;
                StaticString currentStatusKey = StaticString.Empty;
                if (tiers != null && currentLevel >= 0 && currentLevel < tiers.Length)
                {
                    currentUiKey = tiers[currentLevel].UiMapperReference.ElementName;
                    currentStatusKey = tiers[currentLevel].Status.ElementName;
                }
                if (StaticString.IsNullOrEmpty(currentUiKey))
                    currentUiKey = pDef.DefaultUIMapper.ElementName;
                if (!StaticString.IsNullOrEmpty(currentUiKey))
                {
                    c.AtmospherePollutionLevelName = ResolveStatusCategoryTitle(currentUiKey);
                    any = true;
                }
                if (!StaticString.IsNullOrEmpty(currentStatusKey))
                {
                    c.AtmospherePollutionStatusName = ResolveStatusCategoryTitle(currentStatusKey);
                    any = true;
                }

                if (tiers == null || tiers.Length == 0 || !hasWorldSize)
                    return;

                for (int i = 0; i < tiers.Length; i++)
                {
                    FixedPoint thrFp = pDef.GetAtmospherePollutionThresholdValue(i, worldSizeFp);
                    StaticString uiKey = tiers[i].UiMapperReference.ElementName;
                    StaticString statusKey = tiers[i].Status.ElementName;
                    c.AtmospherePollutionTiers.Add(new AtmospherePollutionTierDto
                    {
                        Level = i,
                        LevelName = StaticString.IsNullOrEmpty(uiKey) ? null : ResolveStatusCategoryTitle(uiKey),
                        StatusName = StaticString.IsNullOrEmpty(statusKey) ? null : ResolveStatusCategoryTitle(statusKey),
                        ThresholdExact = NativeValue.Exact(thrFp),
                        TopPolluterFameBonusExact = NativeValue.Exact(tiers[i].FameBonusForTopPolluter)
                    });
                    any = true;
                }

                // Native next-threshold & ETA matching GlobalPollutionTooltipBrick.BindNextPollutionThreshold:
                // nextLevel = AtmospherePollutionLevel + 1; when nextLevel < AtmospherePollution.Length:
                // nextThreshold = pDef.GetAtmospherePollutionThresholdValue(nextLevel, worldSizeFactor);
                // turns = (net > FixedPoint.Epsilon) ? (nextThreshold - stock) / net : null (MaxValue in UI).
                int nextLevel = currentLevel + 1;
                if (nextLevel >= 0 && nextLevel < tiers.Length)
                {
                    FixedPoint nextThrFp = pDef.GetAtmospherePollutionThresholdValue(nextLevel, worldSizeFp);
                    c.NextAtmospherePollutionThresholdExact = NativeValue.Exact(nextThrFp);
                    if (c.NextAtmospherePollutionThresholdExact.HasValue) any = true;
                    if (hasStock && hasTotalNet && totalNetFp > FixedPoint.Epsilon)
                    {
                        FixedPoint remainingFp = nextThrFp - stockFp;
                        if (remainingFp < FixedPoint.Zero) remainingFp = FixedPoint.Zero;
                        FixedPoint etaFp = remainingFp / totalNetFp;
                        c.TurnsToNextAtmosphereThresholdExact = NativeValue.Exact(etaFp);
                        if (c.TurnsToNextAtmosphereThresholdExact.HasValue) any = true;
                    }
                }
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); }
        }

        // Pure read-only L1 call to PollutionManager.GetSettlementPollutionInformation on viewer-OWNED
        // settlements only. Foreign settlements are never passed and foreign territories stay null.
        private static Dictionary<int, OwnTerritoryLivePollution> BuildOwnTerritoryLivePollutionMap(
            int viewerIndex, AIEmpire me, object simViewer)
        {
            if (me?.Settlements == null || simViewer == null || TSettlement == null ||
                FiSandboxPollutionManager == null || MiPmGetSettlementPollutionInfo == null)
                return null;
            try
            {
                object pm = FiSandboxPollutionManager.GetValue(null);
                if (pm == null) return null;
                PollutionDefinition pDef = FiPmDef?.GetValue(pm) as PollutionDefinition;
                Dictionary<ulong, object> ownLive = BuildOwnSettlementMap(simViewer);
                var result = new Dictionary<int, OwnTerritoryLivePollution>();
                var info = default(SettlementPollutionInfo);

                for (int i = 0; i < me.Settlements.Length; i++)
                {
                    var aiSett = me.Settlements[i];
                    if (aiSett == null || aiSett.Empire == null || aiSett.Empire.EmpireIndex != viewerIndex) continue;
                    ulong guid = (ulong)aiSett.SimulationEntityGUID;
                    if (guid == 0UL) continue;

                    object simObj = ownLive != null
                        ? (ownLive.TryGetValue(guid, out object cached) ? cached : null)
                        : SandboxAccess.TryGetRawSimulationEntityObject(guid);
                    if (simObj == null || !TSettlement.IsInstanceOfType(simObj) ||
                        !CompleteHumanStateExtractor.OwnsLiveSettlement(simObj as BaseSimulationEntity, simViewer))
                        continue;

                    object[] args = new object[] { simObj, info };
                    MiPmGetSettlementPollutionInfo.Invoke(pm, args);
                    if (!(args[1] is SettlementPollutionInfo populated)) continue;
                    info = populated;

                    TerritoryPollutionInfo[] terrInfos = populated.TerritoryPollutionInfos;
                    if (terrInfos == null) continue;
                    for (int t = 0; t < terrInfos.Length; t++)
                    {
                        TerritoryPollutionInfo tpi = terrInfos[t];
                        if (tpi.TerritoryIndex < 0) continue;

                        int liveLevel = tpi.PollutionLevel;
                        if (pDef != null)
                        {
                            // Cross-verify with native PollutionDefinition.GetTerritoryPollutionLevel.
                            liveLevel = pDef.GetTerritoryPollutionLevel(tpi.PollutionNet);
                        }

                        decimal? nextTerrThreshold = null;
                        if (pDef != null && pDef.TerritoryPollution != null)
                        {
                            int nextLvl = liveLevel + 1;
                            if (nextLvl >= 0 && nextLvl < pDef.TerritoryPollution.Length)
                            {
                                FixedPoint nextFp = pDef.GetTerritoryPollutionThresholdValue(nextLvl);
                                nextTerrThreshold = NativeValue.Exact(nextFp);
                            }
                        }

                        string liveStatus = StaticString.IsNullOrEmpty(tpi.Status)
                            ? null
                            : ResolveStatusCategoryTitle(tpi.Status);

                        result[tpi.TerritoryIndex] = new OwnTerritoryLivePollution
                        {
                            LivePollutionNetExact = NativeValue.Exact(tpi.PollutionNet),
                            LivePollutionLevel = liveLevel,
                            LivePollutionStatus = liveStatus,
                            NextTerritoryPollutionThresholdExact = nextTerrThreshold
                        };
                    }
                }
                return result.Count > 0 ? result : null;
            }
            catch (Exception) { CaptureDiagnostics.Unavailable(); return null; }
        }
    }
}
