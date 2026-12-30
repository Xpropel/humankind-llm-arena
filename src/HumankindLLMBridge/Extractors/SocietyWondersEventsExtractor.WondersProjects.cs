using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Framework;
using Amplitude.Mercury;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using Math = System.Math;
using UISnapshots = Amplitude.Mercury.Interop.Snapshots;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using AIWorldSnapshot = Amplitude.Mercury.Interop.AI.WorldSnapshot;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIWonderInfo = Amplitude.Mercury.Interop.ArtificialWonderInfo;
using AINationalProjectInfo = Amplitude.Mercury.Interop.AI.Data.NationalProjectInfo;
using UIGameSnapshot = Amplitude.Mercury.Interop.GameSnapshot;
using UIEwcInfo = Amplitude.Mercury.Interop.EmpireWideConstructionInfo;
using UINationalProjectInfo = Amplitude.Mercury.Interop.NationalProjectInfo;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Batch 2 (P0-B): Domain 11 (artificial wonders / empire-wide constructions / national projects / deeds)
    /// rebuilt on viewer-local L1 state. Migrated out of the original extractor file to keep files under the
    /// 1,000-line limit. Every engine value is fail-open: when a source is unreadable the field stays at its
    /// documented "unknown" value (-1 / empty / false) and the legacy AI snapshot path is used as fallback -
    /// no value is ever fabricated and the +100 Fame / era-name / name-to-terrain heuristics are gone.
    /// </summary>
    internal static partial class CompleteHumanStateExtractor
    {
        private const string WonderFameSourceFirstOwner = "FirstOwnerAddFame";
        private const string WonderCostSourceL1Ewc = "L1Ewc";
        private const string WonderCostSourceEngineDef = "EngineDefCost";

        private static void ExtractDomain11WondersAndProjects(
            EmpireCompleteHumanView view,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap, Dictionary<int,CompetitiveDeedDto> deedNotices)
        {
            var wp = view.WondersAndProjects;
            if (me == null) return;
            wp.ClaimInfluenceExact = ResolveWonderInfluenceThreshold(me);
            float? threshold = (float?)wp.ClaimInfluenceExact;
            wp.WonderClaimInfluenceThreshold = threshold;

            if (SandboxWondersL1Access.TryGetClaimAnyFlags(me.EmpireIndex, out bool canClaimAny, out string claimAnyFlags))
            {
                wp.ClaimAnyWonderFailures = !canClaimAny && !string.IsNullOrEmpty(claimAnyFlags) &&
                                            !string.Equals(claimAnyFlags, "None", StringComparison.OrdinalIgnoreCase)
                    ? claimAnyFlags
                    : string.Empty;
            }

            UIGameSnapshot.Data uiData = null;
            try { uiData = UISnapshots.GameSnapshot?.PresentationData; } catch { SocietyRead.Unavailable(); }

            PopulateArtificialWonders(view, me, gameSnap, uiData, threshold);
            if (view.Meta.EmpireIndex==me.EmpireIndex && gameSnap!=null && gameSnap.Turn==view.Meta.Turn)
                ApplyViewerFameQuotes(view,uiData);
            PopulateEmpireWideConstructions(view, me, gameSnap, worldSnap, uiData);
            PopulateNationalProjects(view, me, uiData);
            PopulateCompetitiveDeeds(view, me, gameSnap, uiData, deedNotices);

            LinkOwnWondersToEwcRows(view);
            CrossPopulateWonderBuiltTilesFromEwc(view);
        }

        /// <summary>
        /// Influence threshold needed to claim a wonder: L1 <c>MajorEmpire.WonderCulturalThreshold.Value</c>
        /// (the exact value the engine claim predicate compares against), AI snapshot field as fallback.
        /// </summary>
        private static decimal? ResolveWonderInfluenceThreshold(AIEmpire me)
        {
            if (me==null)return null;
            if (SandboxWondersL1Access.TryGetWonderInfluenceThreshold(me.EmpireIndex,out var threshold))return threshold;
            return NativeValue.ExactPrice(me.WonderInfluenceThreshold);
        }

        // =====================================================================================
        // Artificial wonders (L1 ArtificialWonderManager.ArtificialWonders)
        // =====================================================================================

        private static void PopulateArtificialWonders(
            EmpireCompleteHumanView view,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            UIGameSnapshot.Data uiData,
            float? threshold)
        {
            var wp = view.WondersAndProjects;
            if (me == null) return;

            if (!SandboxWondersL1Access.TryGetWonders(out var wonders) || wonders.Count == 0)
            {
                PopulateArtificialWondersFromAiSnapshot(view, me, gameSnap, uiData, threshold);
                return;
            }

            var l1EwcByPoolIndex = TryBuildL1EwcDictionary();
            for (int i = 0; i < wonders.Count; i++)
            {
                var wonder = wonders[i];
                if (!wonder.HasDefinition) continue;

                var dto = BuildWonderDto(wonder, me, gameSnap, threshold, l1EwcByPoolIndex);
                if (dto==null)continue;
                ApplyWonderEwcState(dto, wonder, me, uiData, l1EwcByPoolIndex, view.DiagnosticsWarnings);
                ProjectViewerRules.RestrictWonder(view.Meta, dto, wonder.HasWorldPosition ? wonder.TileIndex : -1,
                    tile => HasCurrentProjectVision(gameSnap, me.EmpireIndex, tile));
                NativeDescriptorEffectFormatter.PopulateWonderEffects(dto, wonder.Definition);
                wp.ArtificialWonders.Add(dto);
            }
        }

        private static Dictionary<int, SandboxWondersL1Access.EwcL1View> TryBuildL1EwcDictionary(
            List<SandboxWondersL1Access.EwcL1View> rows=null)
        {
            if (rows==null && !SandboxWondersL1Access.TryGetEwcRows(out rows))return null;
            if (rows==null)return null;
            var dictionary = new Dictionary<int, SandboxWondersL1Access.EwcL1View>(rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.PoolAllocationIndex<0 || dictionary.ContainsKey(row.PoolAllocationIndex))return null;
                dictionary[row.PoolAllocationIndex]=row;
            }
            return dictionary;
        }

        private static ArtificialWonderDto BuildWonderDto(
            SandboxWondersL1Access.WonderL1View wonder,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            float? threshold,
            Dictionary<int, SandboxWondersL1Access.EwcL1View> l1EwcByPoolIndex)
        {
            var def = wonder.Definition;
            if (!SandboxWondersL1Access.ReadVisibleClaim(me.EmpireIndex,def.Name,out bool canClaim,out string claimFlags))
                return null;
            var status = (ArtificialWonderStatuses)wonder.StatusRaw;
            bool claimed = status == ArtificialWonderStatuses.Claimed || status == ArtificialWonderStatuses.InConstruction ||
                status == ArtificialWonderStatuses.Built;
            var dto = new ArtificialWonderDto
            {
                DefinitionName = wonder.DefinitionName,
                LocalizedName = LocalizationResolver.LocalizeConstructible(def.Name),
                Status = wonder.StatusName,
                ClaimCheckKnown = true,
                CanClaimNow=canClaim, ClaimFailureFlags=claimFlags,
                EraIndex = ResolveWonderEraIndex(def),
                ClaimerEmpireIndex = claimed ? (int?)wonder.ClaimerEmpireIndex : null,
                ClaimedByEmpireIndex = claimed ? (int?)wonder.ClaimerEmpireIndex : null,
                CurrentEmpireIndex = claimed ? (int?)wonder.CurrentEmpireIndex : null,
                EraAtWhichItWasClaimed = claimed ? wonder.EraAtWhichItWasClaimed : -1,
                EmpireWideConstructionIndex = status == ArtificialWonderStatuses.InConstruction ? wonder.EmpireWideConstructionIndex : -1,
                Column = wonder.HasWorldPosition ? wonder.Column : -1,
                Row = wonder.HasWorldPosition ? wonder.Row : -1,
                IsBuilt = status == ArtificialWonderStatuses.Built,
                IsInConstruction = status == ArtificialWonderStatuses.InConstruction,
                IsClaimedByViewer = claimed && wonder.ClaimerEmpireIndex == me.EmpireIndex,
                ParticipationDefinitionName = def.ParticipationDefinitionName.ToString(),
                WonderInfluenceThreshold = threshold
            };

            // Placement settlement is only resolved for the viewer's own claimed wonder (never a foreign GUID leak).
            if (dto.IsClaimedByViewer && wonder.SettlementGuid != 0UL)
            {
                dto.PlacementSettlementGuid = wonder.SettlementGuid;
                dto.PlacementSettlementName = FindOwnSettlementName(me, wonder.SettlementGuid);
            }

            if (dto.IsClaimedByViewer && SandboxWondersL1Access.TryGetUnclaimFlags(me.EmpireIndex, wonder.Index, out bool canUnclaim, out string unclaimFlags))
            {
                dto.UnclaimAvailabilityKnown = true;
                dto.CanUnclaimNow = canUnclaim;
                dto.UnclaimFailureFlags = unclaimFlags;
            }
            if (SandboxWondersL1Access.TryCanPlaceWonder(me.EmpireIndex, wonder.Index, out bool canPlace))
            {
                dto.PlacementCheckKnown=true;
                dto.CanPlaceNow = canPlace;
            }

            ApplyWonderCost(dto, def, wonder, me.EmpireIndex, l1EwcByPoolIndex);
            ApplyWonderFame(dto, def);
            SandboxWondersL1Access.PopulateWonderPlacementStructures(dto, def);
            return dto;
        }

        private static AIWonderInfo[] TryGetAiWonderData(AIEmpire me, out int length)
        {
            length = 0;
            try
            {
                if (me == null || me.ArtificialWonders.Data == null) return null;
                length = Math.Min(me.ArtificialWonders.Length,me.ArtificialWonders.Data.Length);
                return me.ArtificialWonders.Data;
            }
            catch
            {
                SocietyRead.Unavailable();
                return null;
            }
        }

        /// <summary>
        /// Own-wonder production progress: the allowed global GameSnapshot <c>EmpireWideConstructionInfo</c> array is
        /// indexed by the engine EWC pool allocation index (IL-proven: snapshot row i == World.EmpireWideConstructions
        /// pool index i), so <c>ArtificialWonder.EmpireWideConstructionIndex</c> is an exact link. Foreign rows are never
        /// enriched (progress is own-only).
        /// </summary>
        private static void ApplyWonderEwcState(
            ArtificialWonderDto dto,
            SandboxWondersL1Access.WonderL1View wonder,
            AIEmpire me,
            UIGameSnapshot.Data uiData,
            Dictionary<int, SandboxWondersL1Access.EwcL1View> l1EwcByPoolIndex,
            List<string> warnings = null)
        {
            if (!dto.IsClaimedByViewer) return;
            int ewcIndex = wonder.EmpireWideConstructionIndex;
            if (!dto.IsInConstruction || ewcIndex < 0) return;
            // The presentation row has no lifecycle field. The native synchronizer
            // can leave its timer untouched after an order ends or a slot changes.
            if (l1EwcByPoolIndex==null || !l1EwcByPoolIndex.TryGetValue(ewcIndex,out var active) ||
                !active.IsInConstruction || active.PoolAllocationIndex!=ewcIndex ||
                active.EmpireIndex!=me.EmpireIndex || active.DefinitionName!=dto.DefinitionName ||
                !wonder.HasWorldPosition || wonder.TileIndex<0 || active.TileIndex!=wonder.TileIndex)
            {
                warnings?.Add("WonderEwcLink.Unmatched:" + dto.DefinitionName);
                return;
            }

            var infoArray = TryGetUiEwcInfoArray(uiData,out int infoLength);
            if (infoArray != null && ewcIndex < infoLength)
            {
                var info = infoArray[ewcIndex];
                if (info.IsAllocated && info.EmpireIndex == me.EmpireIndex && info.Definition != null &&
                    info.TileIndex==active.TileIndex && active.CostExact.HasValue &&
                    NativeValue.ExactPrice(info.Cost)==active.CostExact &&
                    info.Definition.Name.ToString()==dto.DefinitionName)
                {
                    ApplyUiEwcInfoToWonder(dto, info);
                }
            }

            ApplyL1EwcRowToWonder(dto, me.EmpireIndex, active);
        }

        private static void ApplyUiEwcInfoToWonder(ArtificialWonderDto dto, UIEwcInfo info)
        {
            float? cost = NativeValue.Price(info.Cost);
            // SynchronizeEmpireWideConstruction skips percentages and timers
            // for an empty cost. Such a pool slot may retain another reading.
            if(cost>0)
            {
                dto.ProductionInvestedRatio=NativeValue.ExactPrice(info.ProductionInvestedInPercent);
                dto.RawProductionTimer=info.NumberOfRemainingProductionTurn;
                dto.RemainingTurns=dto.NumberOfRemainingProductionTurns=NativeValue.FiniteTurns(dto.RawProductionTimer);
            }
            // IsFrozen on this presentation struct tests its flags. It is not
            // the simulation phase. ApplyL1EwcRowToWonder handles that separately.
            if (cost >= 0f && dto.ProductionCostSource != WonderCostSourceL1Ewc)
            {
                dto.EngineProductionCostExact = NativeValue.ExactPrice(info.Cost);
                dto.EngineProductionCost = cost;
                dto.ProductionCost = cost;
                dto.IsEngineProductionCostExact = true;
                dto.ProductionCostSource = WonderCostSourceL1Ewc;
            }
        }

        private static void ApplyL1EwcRowToWonder(
            ArtificialWonderDto dto, int viewerEmpireIndex, SandboxWondersL1Access.EwcL1View row)
        {
            if (row.StatusRaw >= 0)
                dto.IsFrozen = row.StatusRaw == (int)EmpireWideConstructionStatuses.Freezed;
            dto.EwcFailureFlags = row.FailureFlags;
            SandboxWondersL1Access.OwnEwcProgressL1 progress;
            if (SandboxWondersL1Access.TryReadOwnEwcProgress(viewerEmpireIndex, row, out progress))
            {
                if (progress.ProductionInvestedRatio.HasValue)
                    dto.ProductionInvestedRatio = progress.ProductionInvestedRatio;
                if (progress.RawProductionTimer.HasValue)
                {
                    dto.RawProductionTimer = progress.RawProductionTimer;
                    dto.RemainingTurns = dto.NumberOfRemainingProductionTurns = progress.RemainingTurns;
                }
            }
        }

        private static UIEwcInfo[] TryGetUiEwcInfoArray(UIGameSnapshot.Data uiData,out int length)
        {
            length=0;
            try
            {
                if (uiData == null) return null;
                var array = uiData.EmpireWideConstructionInfo;
                if (array.Data==null || array.Length<0 || array.Length>array.Data.Length)return null;
                length=array.Length;
                return array.Data;
            }
            catch
            {
                SocietyRead.Unavailable();
                return null;
            }
        }

        private static void ApplyWonderCost(
            ArtificialWonderDto dto,
            ArtificialWonderDefinition def,
            SandboxWondersL1Access.WonderL1View wonder,
            int viewerEmpireIndex,
            Dictionary<int, SandboxWondersL1Access.EwcL1View> l1EwcByPoolIndex)
        {
            float? cost = null;
            string source = null;
            bool? exact = null;

            // Already started by the viewer: the L1 EWC row holds the final engine cost (may differ from the
            // claim-time summary because placement/city cost modifiers are applied on start).
            if (dto.IsClaimedByViewer && wonder.StatusRaw == (int)ArtificialWonderStatuses.InConstruction &&
                wonder.EmpireWideConstructionIndex >= 0 && l1EwcByPoolIndex != null &&
                l1EwcByPoolIndex.TryGetValue(wonder.EmpireWideConstructionIndex, out var l1Row) &&
                l1Row.EmpireIndex == viewerEmpireIndex && l1Row.IsInConstruction && l1Row.CostExact >= 0m &&
                wonder.HasWorldPosition && wonder.TileIndex>=0 && l1Row.TileIndex==wonder.TileIndex &&
                l1Row.PoolAllocationIndex==wonder.EmpireWideConstructionIndex && l1Row.DefinitionName==dto.DefinitionName)
            {
                dto.EngineProductionCostExact = l1Row.CostExact;
                cost = l1Row.Cost;
                source = WonderCostSourceL1Ewc;
                exact = true;
            }
            else if (SandboxWondersL1Access.TryGetEmpireWideConstructionCost(viewerEmpireIndex, def, out var exactCost))
            {
                // Real pre-claim cost for this viewer empire (same API the forbidden wonder UI snapshot used).
                dto.EngineProductionCostExact = exactCost;
                cost = (float?)exactCost;
                source = WonderCostSourceEngineDef;
                exact = true;
            }

            dto.EngineProductionCost = cost;
            dto.ProductionCost = cost;
            dto.IsEngineProductionCostExact = exact;
            dto.ProductionCostSource = source;
        }

        // The manager registers the first owner as "Empire" before Apply.
        // AccumulateFame applies that empire's bonus at settlement. An amount
        // on the definition is a base value, not a guaranteed final award.
        private static void ApplyWonderFame(ArtificialWonderDto dto, ArtificialWonderDefinition def)
        {
            int? amount=null;
            try
            {
                var effects=def?.FirstOwnerSimulationEventEffects;
                if(effects!=null)
                foreach(var effect in effects)
                {
                    if(!(effect is SimulationEventEffect_AddFame fame) || fame.Hidden ||
                        !ActiveContent(fame.DlcPrerequisite))continue;
                    // There is no engine scalar for an ambiguous list or a dynamic effect.
                    if(amount.HasValue || fame.TargetID!="Empire" || fame.Amount<0 || fame.Amount==int.MaxValue ||
                        !StaticString.IsNullOrEmpty(fame.AmountRpn.RpnDefinition.ElementName))
                    {
                        amount=null;
                        break;
                    }
                    amount=fame.Amount;
                }
            }
            catch { SocietyRead.Unavailable(); amount=null; }
            dto.FirstOwnerFameBaseAmount=amount;
            dto.FameOnFirstCompletion=amount.HasValue && (decimal)(float)amount.Value==amount.Value
                ? (float?)amount.Value : null;
            dto.FameReward=dto.FameOnFirstCompletion;
            dto.FameSource=amount.HasValue ? WonderFameSourceFirstOwner : null;
        }

        private static void ApplyViewerFameQuotes(EmpireCompleteHumanView view, UIGameSnapshot.Data ui)
        {
            try
            {
                var meta = view.Meta;
                if (meta == null || meta.EmpireIndex < 0) return;

                // Prefer synchronous L1 MajorEmpire.FameGainBonus so 1Hz ZeroRender UI snapshot lag
                // never drops viewer fame quotes; fall back to guarded UISnapshots only when L1 is unavailable.
                EmpireInfo quoteActor = default(EmpireInfo);
                bool hasActor = false;
                if (MetaEraL1Facts.TryReadFameGainBonus(meta.EmpireIndex, out FixedPoint l1FameBonus))
                {
                    if (!meta.FameGainBonus.HasValue || NativeValue.Number(l1FameBonus) == meta.FameGainBonus)
                    {
                        quoteActor = new EmpireInfo { FameGainBonus = l1FameBonus };
                        hasActor = true;
                    }
                }
                if (!hasActor && ui != null && meta.FameGainBonus.HasValue &&
                    ReferenceEquals(ui, UISnapshots.GameSnapshot?.PresentationData))
                {
                    var actor = TryGetEmpireInfo(ui, meta.EmpireIndex);
                    if (actor.HasValue && actor.Value.EmpireIndex == meta.EmpireIndex &&
                        NativeValue.Number(actor.Value.FameGainBonus) == meta.FameGainBonus)
                    {
                        quoteActor = actor.Value;
                        hasActor = true;
                    }
                }
                if (!hasActor) return;

                foreach (var w in view.WondersAndProjects.ArtificialWonders)
                {
                    if (w == null || w.IsBuilt || !(w.FirstOwnerFameBaseAmount is int value) || value <= 0) continue;
                    bool own = w.IsClaimedByViewer && w.ClaimerEmpireIndex == meta.EmpireIndex &&
                        (!w.CurrentEmpireIndex.HasValue || w.CurrentEmpireIndex.Value < 0 || w.CurrentEmpireIndex.Value == meta.EmpireIndex) &&
                        (w.Status == nameof(ArtificialWonderStatuses.Claimed) ||
                         w.Status == nameof(ArtificialWonderStatuses.InConstruction));
                    bool open = w.ClaimCheckKnown == true && w.CanClaimNow && !w.IsClaimedByViewer &&
                        !w.IsInConstruction &&
                        (!w.ClaimerEmpireIndex.HasValue || w.ClaimerEmpireIndex.Value < 0) &&
                        (!w.CurrentEmpireIndex.HasValue || w.CurrentEmpireIndex.Value < 0);
                    if (!own && !open) continue;
                    FixedPoint basis = value;
                    if (NativeValue.ExactPrice(basis) != value) continue;
                    var preview = quoteActor.ComputeFameRewardWithBonus(basis);
                    w.ViewerFameAtCurrentBonusExact = NativeValue.ExactPrice(preview);
                }
            }
            catch { SocietyRead.Unavailable(); }
        }

        [NativeSentinel("Returns -1 when wonder era index is unavailable; matches ArtificialWonderDto.EraIndex.")]
        private static int ResolveWonderEraIndex(ArtificialWonderDefinition def)
        {
            try
            {
                int era = def.EraPrerequisite.EraIndex;
                if (era >= 0) return era;
                if (def.EraOfUnlock != null) return def.EraOfUnlock.EraIndex;
            }
            catch
            {
                SocietyRead.Unavailable();
            }
            return -1;
        }

        private static string FindOwnSettlementName(AIEmpire me, ulong settlementGuid)
        {
            try
            {
                if (me?.Settlements == null || settlementGuid == 0UL) return string.Empty;
                for (int i = 0; i < me.Settlements.Length; i++)
                {
                    var settlement = me.Settlements[i];
                    if (settlement != null && (ulong)settlement.SimulationEntityGUID == settlementGuid)
                        return settlement.Name ?? string.Empty;
                }
            }
            catch
            {
                SocietyRead.Unavailable();
            }
            return string.Empty;
        }

        /// <summary>
        /// Legacy degradation path: only reached when the L1 wonder array cannot be reflected. Keeps the previous
        /// AI-snapshot fields (Definition/Status/Claimer/claim flags) but already uses the engine cost/Fame/Era and
        /// structured placement fields, so no heuristic values come back.
        /// </summary>
        private static void PopulateArtificialWondersFromAiSnapshot(
            EmpireCompleteHumanView view,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            UIGameSnapshot.Data uiData,
            float? threshold)
        {
            var wp = view.WondersAndProjects;
            var aiData = TryGetAiWonderData(me, out int aiLength);
            if (aiData == null || aiLength == 0) return;

            for (int i = 0; i < aiLength; i++)
            {
                var aiWonder = aiData[i];
                if (aiWonder.Definition == null) continue;
                var def = aiWonder.Definition;
                if (!SandboxWondersL1Access.ReadVisibleClaim(me.EmpireIndex,def.Name,out bool canClaim,out string claimFlags))
                    continue;
                bool claimed = aiWonder.Status == ArtificialWonderStatuses.Claimed || aiWonder.Status == ArtificialWonderStatuses.InConstruction ||
                    aiWonder.Status == ArtificialWonderStatuses.Built;
                var dto = new ArtificialWonderDto
                {
                    DefinitionName = def.Name.ToString(),
                    LocalizedName = LocalizationResolver.LocalizeConstructible(def.Name),
                    Status = aiWonder.Status.ToString(),
                    EraIndex = ResolveWonderEraIndex(def),
                    ClaimerEmpireIndex = claimed ? (int?)aiWonder.ClaimerEmpireIndex : null,
                    ClaimedByEmpireIndex = claimed ? (int?)aiWonder.ClaimerEmpireIndex : null,
                    CurrentEmpireIndex = claimed ? (int?)aiWonder.CurrentEmpireIndex : null,
                    IsBuilt = aiWonder.Status == ArtificialWonderStatuses.Built,
                    IsInConstruction = aiWonder.Status == ArtificialWonderStatuses.InConstruction,
                    IsClaimedByViewer = claimed && aiWonder.ClaimerEmpireIndex == me.EmpireIndex,
                    ClaimCheckKnown=true,
                    CanClaimNow = canClaim,
                    ClaimFailureFlags = claimFlags,
                    ParticipationDefinitionName = def.ParticipationDefinitionName.ToString(),
                    WonderInfluenceThreshold = threshold
                };
                ProjectViewerRules.RestrictWonder(view.Meta, dto, -1, null);
                ApplyWonderCost(dto, def, default, me.EmpireIndex, null);
                ApplyWonderFame(dto, def);
                SandboxWondersL1Access.PopulateWonderPlacementStructures(dto, def);
                NativeDescriptorEffectFormatter.PopulateWonderEffects(dto, def);
                wp.ArtificialWonders.Add(dto);
            }
        }

        // =====================================================================================
        // Empire-wide constructions (allowed global GameSnapshot + L1 World.EmpireWideConstructions)
        // =====================================================================================

        private static void PopulateEmpireWideConstructions(
            EmpireCompleteHumanView view,
            AIEmpire me,
            AIGameSnapshot gameSnap,
            AIWorldSnapshot worldSnap,
            UIGameSnapshot.Data uiData)
        {
            var wp = view.WondersAndProjects;
            if (me == null) return;
            int viewerEmpireIndex = me.EmpireIndex;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            bool hasL1Pool = SandboxWondersL1Access.TryGetEwcPoolRows(out var l1Rows);
            bool hasL1Rows = hasL1Pool && l1Rows != null && l1Rows.Count > 0;
            var infoArray = TryGetUiEwcInfoArray(uiData, out int infoLength);

            // 1) Synchronous L1 Sandbox.World.EmpireWideConstructions pool primary for both own and
            // visible foreign rows: prevents mid-turn projects from dropping and cancelled foreign EWCs
            // from lingering in 1Hz PresentationData under ZeroRender.
            if (hasL1Pool)
            {
                for (int i = 0; i < l1Rows.Count; i++)
                {
                    var row = l1Rows[i];
                    int empireIndex = row.EmpireIndex;
                    if (empireIndex < 0 || !row.HasDefinition) continue;
                    bool own = empireIndex == viewerEmpireIndex;
                    int tileIndex = row.TileIndex;
                    if (!own && !ProjectViewerRules.VisibleSite(view.Meta, empireIndex, tileIndex,
                            tile => HasCurrentProjectVision(gameSnap, viewerEmpireIndex, tile)))
                        continue;

                    string key = BuildEwcKey(empireIndex, row.DefinitionName, tileIndex);
                    if (!seen.Add(key)) continue;

                    if (own)
                    {
                        var dto = BuildEwcDtoFromL1Row(row);
                        if (infoArray != null && row.PoolAllocationIndex >= 0 && row.PoolAllocationIndex < infoLength)
                        {
                            var uiInfo = infoArray[row.PoolAllocationIndex];
                            if (uiInfo.IsAllocated && uiInfo.Definition != null && uiInfo.EmpireIndex == viewerEmpireIndex &&
                                uiInfo.TileIndex == tileIndex && uiInfo.Definition.Name.ToString() == row.DefinitionName &&
                                NativeValue.ExactPrice(uiInfo.Cost) == row.CostExact)
                                dto.PresentationFailureFlags = uiInfo.FailureFlags.ToString();
                        }
                        AddEwcRow(wp, dto);
                    }
                    else
                    {
                        var dto = new EmpireWideConstructionDto
                        {
                            DefinitionName = row.DefinitionName, LocalizedName = LocalizationResolver.LocalizeConstructible(row.Definition.Name),
                            ParticipationDefinitionName = row.ParticipationDefinitionName, EmpireIndex = empireIndex, TileIndex = tileIndex,
                            Cost = null, CostExact = null, IsAllocated = true, PoolAllocationIndex = -1, VisibleSiteOnly = true, Status = null
                        };
                        PopulateEmpireWideConstructionMetadata(dto, row.Definition);
                        AddEwcRow(wp, dto);
                    }
                }
                if (hasL1Rows) BindOwnProjectType(wp, viewerEmpireIndex, l1Rows);
                EnrichOwnEmpireWideConstructions(wp, viewerEmpireIndex);
                return;
            }

            // 2) Fallback when L1 pool reflection is unavailable: 1Hz GameSnapshot presentation rows.
            if (infoArray != null && infoLength > 0)
            {
                for (int i = 0; i < infoLength; i++)
                {
                    var info = infoArray[i];
                    if (!info.IsAllocated || info.Definition == null) continue;
                    int empireIndex = info.EmpireIndex;
                    if (empireIndex < 0) continue;
                    bool own = empireIndex == viewerEmpireIndex;
                    int tileIndex = info.TileIndex;

                    if (!own && !ProjectViewerRules.VisibleSite(view.Meta, empireIndex, tileIndex,
                            tile => HasCurrentProjectVision(gameSnap, viewerEmpireIndex, tile)))
                        continue;

                    string definitionName = info.Definition.Name.ToString();
                    string key = BuildEwcKey(empireIndex, definitionName, tileIndex);
                    if (!seen.Add(key)) continue;

                    var dto = new EmpireWideConstructionDto
                    {
                        DefinitionName = definitionName,
                        LocalizedName = LocalizationResolver.LocalizeConstructible(info.Definition.Name),
                        ParticipationDefinitionName = info.Definition.ParticipationDefinitionName.ToString(),
                        EmpireIndex = empireIndex,
                        TileIndex = tileIndex,
                        Cost = own ? NativeValue.Price(info.Cost) : null,
                        CostExact = own ? NativeValue.ExactPrice(info.Cost) : null,
                        IsAllocated = true,
                        PoolAllocationIndex = own ? i : -1,
                        VisibleSiteOnly = !own,
                        Status = null
                    };
                    PopulateEmpireWideConstructionMetadata(dto, info.Definition);
                    if (own) PopulateOwnEwcProgress(dto, info, null);
                    AddEwcRow(wp, dto);
                }
            }

            // 3) AI world snapshot fallback when L1 pool is unavailable.
            if (worldSnap?.EmpireWideConstructions.Data != null && worldSnap.EmpireWideConstructions.Length > 0)
            {
                int ewcCount = Math.Min(worldSnap.EmpireWideConstructions.Length, worldSnap.EmpireWideConstructions.Data.Length);
                for (int i = 0; i < ewcCount; i++)
                {
                    var ewc = worldSnap.EmpireWideConstructions[i];
                    if (ewc.PoolAllocationIndex < 0 || ewc.PoolAllocationIndex != i || ewc.Definition == null) continue;
                    if (ewc.Status == EmpireWideConstructionStatuses.Finished || ewc.Status == EmpireWideConstructionStatuses.Cancelled || ewc.Status == EmpireWideConstructionStatuses.BoughtOut) continue;
                    int empireIndex = ewc.EmpireIndex;
                    if (empireIndex < 0) continue;
                    int tileIndex = ewc.TileIndex;
                    if (empireIndex != viewerEmpireIndex &&
                        !ProjectViewerRules.VisibleSite(view.Meta, empireIndex, tileIndex,
                            tile => HasCurrentProjectVision(gameSnap, viewerEmpireIndex, tile)))
                        continue;

                    string definitionName = ewc.Definition.Name.ToString();
                    string key = BuildEwcKey(empireIndex, definitionName, tileIndex);
                    if (!seen.Add(key)) continue;

                    var dto = new EmpireWideConstructionDto
                    {
                        DefinitionName = definitionName,
                        LocalizedName = LocalizationResolver.LocalizeConstructible(ewc.Definition.Name),
                        ParticipationDefinitionName = ewc.Definition.ParticipationDefinitionName.ToString(),
                        EmpireIndex = empireIndex,
                        TileIndex = tileIndex,
                        Cost = empireIndex == viewerEmpireIndex ? NativeValue.Price(ewc.Cost) : null,
                        CostExact = empireIndex == viewerEmpireIndex ? NativeValue.ExactPrice(ewc.Cost) : null,
                        VisibleSiteOnly = empireIndex != viewerEmpireIndex,
                        Status = empireIndex == viewerEmpireIndex ? ewc.Status.ToString() : null,
                        IsAllocated = true, PoolAllocationIndex = -1
                    };
                    PopulateEmpireWideConstructionMetadata(dto, ewc.Definition);
                    if (empireIndex == viewerEmpireIndex)
                    {
                        dto.InvestedExact = NativeValue.ExactPrice(ewc.InvestedResource);
                        dto.InvestedResource = dto.Invested = (float?)dto.InvestedExact;
                        dto.PoolAllocationIndex = ewc.PoolAllocationIndex;
                        dto.IsFrozen = ewc.Status == EmpireWideConstructionStatuses.Freezed;
                    }
                    AddEwcRow(wp, dto);
                }
            }
            EnrichOwnEmpireWideConstructions(wp, viewerEmpireIndex);
        }

        private static void AddEwcRow(WondersAndProjectsState wp, EmpireWideConstructionDto dto)
        {
            if (dto == null || string.IsNullOrEmpty(dto.DefinitionName)) return;
            wp.EmpireWideConstructions.Add(dto);
        }

        private static string BuildEwcKey(int empireIndex, string definitionName, int tileIndex)
            => string.Concat(empireIndex.ToString(), ":", definitionName ?? string.Empty, ":", tileIndex.ToString());

        private static bool HasCurrentProjectVision(AIGameSnapshot game, int viewer, int tile)
        {
            return game != null && game.IsPositionExploredFor(tile, viewer) && game.IsPositionVisibleFor(tile, viewer);
        }

        private static void ApplyOwnEwcProgressToDto(
            EmpireWideConstructionDto dto, SandboxWondersL1Access.OwnEwcProgressL1 progress)
        {
            if (progress.ProductionInvestedRatio.HasValue)
            {
                dto.ProductionInvestedRatio = progress.ProductionInvestedRatio;
                dto.InvestedPercent = progress.InvestedPercent;
            }
            if (progress.ProductionGainRatio.HasValue)
                dto.ProductionGainRatio = progress.ProductionGainRatio;
            if (progress.ProductionGainPerTurnExact.HasValue)
            {
                dto.ProductionGainPerTurnExact = progress.ProductionGainPerTurnExact;
                dto.ProductionGainPerTurn = (float?)progress.ProductionGainPerTurnExact;
            }
            if (progress.RawProductionTimer.HasValue)
            {
                dto.RawProductionTimer = progress.RawProductionTimer;
                dto.RemainingTurns = dto.NumberOfRemainingProductionTurns = progress.RemainingTurns;
            }
        }

        /// <summary>Own-progress fields: exact L1 FixedPoint progress/ETA primary (supersedes stale UI), UI fallback only when L1 lacks a field.</summary>
        private static void PopulateOwnEwcProgress(
            EmpireWideConstructionDto dto,
            UIEwcInfo info,
            SandboxWondersL1Access.EwcL1View? l1Row)
        {
            dto.InvestedExact = l1Row?.InvestedExact;
            dto.Invested = dto.InvestedResource = (float?)dto.InvestedExact;
            bool l1Matched = l1Row.HasValue && l1Row.Value.IsInConstruction && l1Row.Value.CostExact == dto.CostExact;
            SandboxWondersL1Access.OwnEwcProgressL1 l1Progress;
            if (l1Matched && SandboxWondersL1Access.TryReadOwnEwcProgress(dto.EmpireIndex, l1Row.Value, out l1Progress))
                ApplyOwnEwcProgressToDto(dto, l1Progress);
            if (dto.CostExact > 0 && l1Matched)
            {
                if (!dto.ProductionInvestedRatio.HasValue)
                {
                    dto.ProductionInvestedRatio = NativeValue.ExactPrice(info.ProductionInvestedInPercent);
                    dto.InvestedPercent = (float?)dto.ProductionInvestedRatio;
                }
                if (!dto.ProductionGainRatio.HasValue)
                    dto.ProductionGainRatio = NativeValue.Exact(info.ProductionGainInPercent);
                if (!dto.RawProductionTimer.HasValue)
                {
                    dto.RawProductionTimer = info.NumberOfRemainingProductionTurn;
                    dto.RemainingTurns = dto.NumberOfRemainingProductionTurns = NativeValue.FiniteTurns(dto.RawProductionTimer);
                }
            }
            dto.IsFrozen = l1Row.HasValue && l1Row.Value.StatusRaw>=0
                ? (bool?)(l1Row.Value.StatusRaw==(int)EmpireWideConstructionStatuses.Freezed) : null;

            // Preserve both native sources when the presentation and simulation frames differ.
            dto.PresentationFailureFlags = info.FailureFlags.ToString();
            dto.FailureFlags = l1Row?.FailureFlags ?? dto.PresentationFailureFlags;

            if (l1Row.HasValue && l1Row.Value.SettlementParticipations != null)
            {
                dto.ParticipantsObserved = true;
                dto.ParticipatingSettlementGuids = new List<ulong>(l1Row.Value.SettlementParticipations);
            }
        }

        private static void EnrichEwcDtoFromL1(EmpireWideConstructionDto dto, List<SandboxWondersL1Access.EwcL1View> l1Rows)
        {
            for (int i = 0; i < l1Rows.Count; i++)
            {
                var row = l1Rows[i];
                if (row.EmpireIndex != dto.EmpireIndex || row.PoolAllocationIndex != dto.PoolAllocationIndex) continue;
                if (!string.Equals(row.DefinitionName, dto.DefinitionName, StringComparison.OrdinalIgnoreCase)) continue;
                if (row.TileIndex >= 0 && dto.TileIndex >= 0 && row.TileIndex != dto.TileIndex) continue;
                dto.PoolAllocationIndex = row.PoolAllocationIndex;
                PopulateEmpireWideConstructionMetadata(dto, row.Definition);
                dto.Invested = dto.InvestedResource = row.InvestedResource;
                dto.FailureFlags = row.FailureFlags;
                if (row.StatusRaw >= 0) dto.IsFrozen = row.StatusRaw == (int)EmpireWideConstructionStatuses.Freezed;
                dto.InvestedExact = row.InvestedExact;
                if (row.SettlementParticipations != null) { dto.ParticipantsObserved = true; dto.ParticipatingSettlementGuids = new List<ulong>(row.SettlementParticipations); }
                if (SandboxWondersL1Access.TryReadOwnEwcProgress(row.EmpireIndex, row, out var l1Progress)) ApplyOwnEwcProgressToDto(dto, l1Progress);
                return;
            }
        }

        private static EmpireWideConstructionDto BuildEwcDtoFromL1Row(SandboxWondersL1Access.EwcL1View row)
        {
            var dto = new EmpireWideConstructionDto
            {
                DefinitionName = row.DefinitionName,
                LocalizedName = LocalizationResolver.LocalizeConstructible(row.Definition.Name),
                ParticipationDefinitionName = row.ParticipationDefinitionName,
                EmpireIndex = row.EmpireIndex,
                TileIndex = row.TileIndex,
                Cost = row.Cost,
                VisibleSiteOnly = false,
                Status = row.StatusName,
                PoolAllocationIndex = row.PoolAllocationIndex,
                IsAllocated = true,
                IsFrozen = row.StatusRaw<0 ? (bool?)null : row.StatusRaw==(int)EmpireWideConstructionStatuses.Freezed,
                CostExact = row.CostExact, InvestedExact = row.InvestedExact,
                FailureFlags = row.FailureFlags
            };
            PopulateEmpireWideConstructionMetadata(dto, row.Definition);
            dto.Invested = row.InvestedResource;
            dto.InvestedResource = row.InvestedResource;
            if (row.SettlementParticipations != null)
            {
                dto.ParticipantsObserved = true;
                dto.ParticipatingSettlementGuids = new List<ulong>(row.SettlementParticipations);
            }
            SandboxWondersL1Access.OwnEwcProgressL1 l1Progress;
            if (SandboxWondersL1Access.TryReadOwnEwcProgress(row.EmpireIndex, row, out l1Progress))
                ApplyOwnEwcProgressToDto(dto, l1Progress);
            return dto;
        }

        // Re-link only two already visible records for the same location. Own
        // projects also require the original live pool slot. A foreign record
        // never gets a slot and cannot disclose a new coordinate via this mirror.
        private static bool SameWonderProjectSite(TurnMetaAndVictoryState meta, ArtificialWonderDto w, EmpireWideConstructionDto e)
        {
            if (meta==null || w==null || e==null || w.IsBuilt || !w.IsInConstruction || !e.IsAllocated ||
                w.ClaimerEmpireIndex is not >=0 || w.ClaimerEmpireIndex!=e.EmpireIndex || w.ClaimedByEmpireIndex!=e.EmpireIndex ||
                w.CurrentEmpireIndex>=0 && w.CurrentEmpireIndex!=e.EmpireIndex ||
                string.IsNullOrEmpty(w.DefinitionName) || w.DefinitionName!=e.DefinitionName ||
                w.Column<0 || w.Column>=meta.WorldWidth || w.Row<0 || w.Row>=meta.WorldHeight ||
                (long)w.Row*meta.WorldWidth+w.Column!=e.TileIndex)return false;
            if (e.EmpireIndex!=meta.EmpireIndex)return e.VisibleSiteOnly==true && !w.IsClaimedByViewer;
            return w.IsClaimedByViewer && e.VisibleSiteOnly==false &&
                w.EmpireWideConstructionIndex>=0 && w.EmpireWideConstructionIndex==e.PoolAllocationIndex &&
                (e.Status==nameof(EmpireWideConstructionStatuses.InConstruction) ||
                 e.Status==nameof(EmpireWideConstructionStatuses.Freezed));
        }

        /// <summary>Copies engine progress only from the viewer's own, independently bound row.</summary>
        private static void LinkOwnWondersToEwcRows(EmpireCompleteHumanView view)
        {
            var wp = view.WondersAndProjects;
            for (int w = 0; w < wp.ArtificialWonders.Count; w++)
            {
                var wonder = wp.ArtificialWonders[w];
                if (!wonder.IsClaimedByViewer || !wonder.IsInConstruction) continue;
                if (wonder.ProductionInvestedRatio.HasValue && wonder.RawProductionTimer.HasValue && wonder.IsFrozen.HasValue) continue;
                for (int e = 0; e < wp.EmpireWideConstructions.Count; e++)
                {
                    var ewc = wp.EmpireWideConstructions[e];
                    if (ewc.EmpireIndex!=view.Meta.EmpireIndex || !SameWonderProjectSite(view.Meta,wonder,ewc) ||
                        !wonder.EngineProductionCostExact.HasValue || wonder.EngineProductionCostExact!=ewc.CostExact)continue;
                    if (!wonder.ProductionInvestedRatio.HasValue && ewc.ProductionInvestedRatio.HasValue)
                        wonder.ProductionInvestedRatio=ewc.ProductionInvestedRatio;
                    if (!wonder.RawProductionTimer.HasValue && ewc.RawProductionTimer.HasValue)
                    {
                        wonder.RawProductionTimer=ewc.RawProductionTimer;
                        wonder.NumberOfRemainingProductionTurns=ewc.NumberOfRemainingProductionTurns;
                        wonder.RemainingTurns=ewc.RemainingTurns;
                    }
                    if (!wonder.IsFrozen.HasValue) wonder.IsFrozen = ewc.IsFrozen;
                    if (string.IsNullOrEmpty(wonder.EwcFailureFlags)) wonder.EwcFailureFlags = ewc.FailureFlags;
                    break;
                }
            }
        }

        /// <summary>
        /// Legacy mirror kept for old renderers that only read <c>BuiltTileIndex</c>: a claimed wonder whose EWC row
        /// already has a placement tile gets that tile index (foreign rows require contact and current vision).
        /// </summary>
        private static void CrossPopulateWonderBuiltTilesFromEwc(EmpireCompleteHumanView view)
        {
            var wp = view.WondersAndProjects;
            for (int e = 0; e < wp.EmpireWideConstructions.Count; e++)
            {
                var ewc = wp.EmpireWideConstructions[e];
                // B-M2: tile index 0 is the legal (0,0) corner; only negative indexes are invalid sentinels.
                if (ewc.TileIndex < 0) continue;
                for (int w = 0; w < wp.ArtificialWonders.Count; w++)
                {
                    var wonder = wp.ArtificialWonders[w];
                    if (!wonder.IsInConstruction || wonder.BuiltTileIndex >= 0) continue;
                    if (!SameWonderProjectSite(view.Meta,wonder,ewc))continue;
                    wonder.BuiltTileIndex = ewc.TileIndex;
                    break;
                }
            }
        }

        // =====================================================================================
        // National projects (allowed global GameSnapshot NationalProjectInfo + AI snapshot Level fallback)
        // =====================================================================================

        private static void PopulateNationalProjects(EmpireCompleteHumanView view,AIEmpire me,UIGameSnapshot.Data uiData)
        {
            if (me==null || me.EmpireIndex<0 || view.Meta.EmpireIndex!=me.EmpireIndex)return;
            var ai=TryGetAiNationalProjectData(me,out int aiLength);
            var ui=TryGetUiNationalProjectInfoArray(uiData,out int uiLength);
            ReadNationalProjects(view,ai,aiLength,ui,uiLength);
        }

        private static UINationalProjectInfo[] TryGetUiNationalProjectInfoArray(UIGameSnapshot.Data uiData,out int length)
        {
            length=0;
            try
            {
                if (uiData == null) return null;
                var array = uiData.NationalProjectInfo;
                if (array.Data==null || array.Length<0 || array.Length>array.Data.Length)return null;
                length=array.Length;
                return array.Data;
            }
            catch
            {
                SocietyRead.Unavailable();
                return null;
            }
        }

        private static AINationalProjectInfo[] TryGetAiNationalProjectData(AIEmpire me, out int length)
        {
            length = 0;
            try
            {
                if (me == null || me.NationalProjectsInfo.Data == null) return null;
                if (me.NationalProjectsInfo.Length<0 || me.NationalProjectsInfo.Length>me.NationalProjectsInfo.Data.Length)return null;
                length = me.NationalProjectsInfo.Length;
                return me.NationalProjectsInfo.Data;
            }
            catch
            {
                SocietyRead.Unavailable();
                return null;
            }
        }

        // =====================================================================================
        // Competitive deeds (unchanged Batch 1 behavior)
        // =====================================================================================

        // =====================================================================================
        // Participation/queue real-cost lookup (called by MapAndSettlementExtractor)
        // =====================================================================================

        /// <summary>
        /// Resolves the viewer's parent empire-wide construction for a construction-queue participation /
        /// available-construction row. Kept as an extractor-facing wrapper; implementation lives in
        /// <see cref="SandboxWondersL1Access"/> (L1-first, allowed snapshot fallback, legacy AI world last).
        /// </summary>
        private static bool TryFindOwnEmpireWideConstructionForParticipation(
            AIWorldSnapshot worldSnap,
            int empireIndex,
            ConstructibleDefinition constructibleDef,
            string partDefName,
            out decimal? realCost,
            out decimal? realInvested)
        {
            return SandboxWondersL1Access.TryFindOwnEmpireWideConstructionForParticipation(
                worldSnap, empireIndex, constructibleDef, partDefName, out realCost, out realInvested);
        }

        private static void EnrichOwnEmpireWideConstructions(WondersAndProjectsState wp, int viewerEmpireIndex)
        {
            if (wp?.EmpireWideConstructions == null || viewerEmpireIndex < 0) return;
            for (int i = 0; i < wp.EmpireWideConstructions.Count; i++)
            {
                var ewc = wp.EmpireWideConstructions[i];
                if (ewc == null || ewc.EmpireIndex != viewerEmpireIndex) continue;
                if (!ewc.ProductionGainPerTurnExact.HasValue)
                {
                    ewc.ProductionGainPerTurnExact = SandboxWondersL1Access.ReadOwnProjectGain(viewerEmpireIndex, ewc);
                    ewc.ProductionGainPerTurn = (float?)ewc.ProductionGainPerTurnExact;
                }
            }
        }
    }
}
