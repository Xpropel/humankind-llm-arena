using System;
using System.Collections.Generic;
using System.Reflection;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Simulation;
using HarmonyLib;
using HumankindArena.Contracts;
using HumankindArena.PlayerScope;
using Math = System.Math;
using AIGameSnapshot = Amplitude.Mercury.Interop.AI.GameSnapshot;
using SimDiplomaticAction = Amplitude.Mercury.Data.Simulation.DiplomaticAction;
using SimDiplomaticBadge = Amplitude.Mercury.Data.Simulation.DiplomaticBadge;
using UIGameData = Amplitude.Mercury.Interop.GameSnapshot.Data;

namespace HumankindLLMBridge
{
    /// <summary>
    /// Viewer-symmetric, FoW-safe L1 diplomatic action cost, badge delta, destination agreement,
    /// and known partner surrender-territory term helpers. Zero E0-only UI snapshot reads.
    /// </summary>
    internal static class DiplomacyActionCostFacts
    {
        private const int BadgeCount = (int)SimDiplomaticBadge.Count;

        private static readonly Type SimRelationType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticRelation");
        private static readonly Type BaseDiplomaticStateType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.BaseDiplomaticState");
        private static readonly Type AgreementHelperType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.DiplomaticAgreementHelper");
        private static readonly Type SettlementSimType = AccessTools.TypeByName("Amplitude.Mercury.Simulation.Settlement");
        private static readonly FieldInfo FiSettlementEntityName = SettlementSimType != null
            ? AccessTools.Field(SettlementSimType, "EntityName")
            : null;

        private static readonly FieldInfo FiRelationDiplomaticState = SimRelationType != null
            ? AccessTools.Field(SimRelationType, "DiplomaticState")
            : null;
        private static readonly FieldInfo FiRelationCurrentAgreements = SimRelationType != null
            ? AccessTools.Field(SimRelationType, "CurrentAgreements")
            : null;
        private static readonly FieldInfo FiRelationAllStates = SimRelationType != null
            ? AccessTools.Field(SimRelationType, "AllStates")
            : null;
        private static readonly FieldInfo FiStateCurrentTreatyInfo = BaseDiplomaticStateType != null
            ? AccessTools.Field(BaseDiplomaticStateType, "CurrentTreatyInfo")
            : null;
        private static readonly FieldInfo FiStateCurrentAgreementsInfo = BaseDiplomaticStateType != null
            ? AccessTools.Field(BaseDiplomaticStateType, "CurrentAgreementsInfo")
            : null;
        private static readonly FieldInfo FiStateLowestAgreements = BaseDiplomaticStateType != null
            ? AccessTools.Field(BaseDiplomaticStateType, "LowestAgreements")
            : null;
        private static readonly FieldInfo FiStateHighestAgreements = BaseDiplomaticStateType != null
            ? AccessTools.Field(BaseDiplomaticStateType, "HighestAgreements")
            : null;

        private static readonly MethodInfo MiFillDiplomaticBadgesFor = BaseDiplomaticStateType != null
            ? AccessTools.Method(BaseDiplomaticStateType, "FillDiplomaticBadgesFor",
                new[] { typeof(SimDiplomaticAction), typeof(int), typeof(int[]).MakeByRefType(), typeof(int[]).MakeByRefType() })
            : null;
        private static readonly MethodInfo MiFillTreatyUpdateInfo = BaseDiplomaticStateType != null
            ? AccessTools.Method(BaseDiplomaticStateType, "FillTreatyUpdateInfo",
                new[] { typeof(TreatyType), typeof(TreatyUpdateInfo).MakeByRefType() })
            : null;
        private static readonly MethodInfo MiFillAgreementsBound = BaseDiplomaticStateType != null
            ? AccessTools.Method(BaseDiplomaticStateType, "FillAgreementsBound",
                new[] { typeof(Agreements).MakeByRefType(), typeof(Agreements).MakeByRefType() })
            : null;

        private static readonly MethodInfo MiFillUpgradedAgreements = AgreementHelperType != null
            ? AccessTools.Method(AgreementHelperType, "FillUpgradedAgreements",
                new[] { typeof(AgreementCategory), typeof(Agreements).MakeByRefType(), typeof(Agreements).MakeByRefType(), typeof(Agreements).MakeByRefType() })
            : null;
        private static readonly MethodInfo MiClampAgreements = AgreementHelperType != null
            ? AccessTools.Method(AgreementHelperType, "ClampAgreements",
                new[] { typeof(Agreements).MakeByRefType(), typeof(Agreements).MakeByRefType(), typeof(Agreements).MakeByRefType() })
            : null;

        // DiplomaticEmbassy.Synchronize writes influence, not MyEmpireMoneyCost.
        // ExecuteAction reads the actual transfer from the countered proposition.
        // A future counter quote and an unpriced action are not a cash payment.
        internal static decimal? ResolveActionMoneyCost(
            TurnMetaAndVictoryState meta, MajorDiplomaticRelationDto relation, SimDiplomaticAction action) =>
            EmbassyBinding.SigningTransfer(meta, relation, action.ToString());

        // Gift price is a field of this player's live draft. Demand totals are computed
        // only by the client's DemandBundle.Payment from the complete visible claims.
        internal static void ApplyPostDemandGiftAndSurrenderFacts(EmpireCompleteHumanView view)
        {
            if (view?.Meta == null || view.Diplomacy?.MajorRelations == null) return;
            int viewer = view.Meta.EmpireIndex;
            if (viewer < 0) return;

            var surrenders = view.Diplomacy.SurrenderPropositions;

            for (int i = 0; i < view.Diplomacy.MajorRelations.Count; i++)
            {
                var relDto = view.Diplomacy.MajorRelations[i];
                if (relDto == null || relDto.OtherEmpireIndex == viewer) continue;
                int peer = relDto.OtherEmpireIndex;

                var draft = relDto.GiftDraft;
                if (draft != null && !draft.CancelOnly && draft.Sender == viewer && draft.Recipient == peer &&
                    draft.Money >= 0m && draft.Influence >= 0m && DiplomaticViewerRules.KnowsMajor(view.Meta, peer) &&
                    GiftBinding.CanReview(view, relDto) && relDto.AvailableActions != null)
                {
                    foreach (var option in relDto.AvailableActions)
                    {
                        if (option?.Action != nameof(SimDiplomaticAction.ProposeGift)) continue;
                        option.MoneyCostExact = draft.Money;
                        option.MoneyCost = (float?)draft.Money;
                        option.InfluenceCostExact = draft.Influence;
                        option.InfluenceCost = (float?)draft.Influence;
                    }
                }

                // Viewer-safe SubmissionCostExact: only forward from an active viewer-readable
                // SurrenderProposition where viewer is the winner forcing/evaluating peer's surrender
                // (never invoke GetSubmissionWarCost out-of-band during peace, which reads unexplored territories).
                if (surrenders != null)
                {
                    for (int s = 0; s < surrenders.Count; s++)
                    {
                        var sp = surrenders[s];
                        if (sp == null || sp.WinnerEmpireIndex != viewer || sp.LoserEmpireIndex != peer) continue;
                        if (!sp.SubmissionWarCostExact.HasValue) continue;
                        if (!DiplomaticViewerRules.CanReadSurrender(viewer, sp.WinnerEmpireIndex, sp.LoserEmpireIndex, sp.EmpireToFill, sp.Status))
                            continue;
                        relDto.SubmissionCostExact = sp.SubmissionWarCostExact;
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// Evaluates reputation badge deltas via BaseDiplomaticState.FillDiplomaticBadgesFor(...)
        /// (with AI snapshot pure-delta fallback). Only non-zero deltas are emitted; partner deltas
        /// are strictly gated on IsFullyKnown &amp;&amp; ReputationVisibility.FullContact.
        /// </summary>
        internal static void FillActionBadgeDeltas(
            DiplomaticActionOptionDto option,
            object simRelation,
            int viewerEmpireIndex,
            int[] ownCurrentBadges,
            int[] partnerCurrentBadges,
            bool partnerBadgesVisible,
            SimDiplomaticAction action,
            DiplomaticActionInfo aiActionInfo)
        {
            if (option == null || viewerEmpireIndex < 0) return;

            int[] myDelta = null;
            int[] otherDelta = null;
            bool readFromL1 = TryFillBadgesFromL1(simRelation, action, viewerEmpireIndex, out myDelta, out otherDelta);
            if (!readFromL1)
            {
                if (aiActionInfo.Badges != null && aiActionInfo.Badges.Length == BadgeCount &&
                    aiActionInfo.OtherBadges != null && aiActionInfo.OtherBadges.Length == BadgeCount)
                {
                    myDelta = aiActionInfo.Badges;
                    otherDelta = aiActionInfo.OtherBadges;
                }
                else
                {
                    return;
                }
            }

            option.MyBadgeDeltas = BuildBadgeDeltaList(myDelta, ownCurrentBadges);
            option.PartnerBadgeDeltas = partnerBadgesVisible
                ? BuildBadgeDeltaList(otherDelta, partnerCurrentBadges)
                : null;
        }

        private static bool TryFillBadgesFromL1(
            object simRelation,
            SimDiplomaticAction action,
            int initiatorEmpireIndex,
            out int[] myDelta,
            out int[] otherDelta)
        {
            myDelta = null;
            otherDelta = null;
            if (simRelation == null || FiRelationDiplomaticState == null || MiFillDiplomaticBadgesFor == null)
                return false;
            try
            {
                object diplomaticState = FiRelationDiplomaticState.GetValue(simRelation);
                if (diplomaticState == null) return false;
                var mine = new int[BadgeCount];
                var theirs = new int[BadgeCount];
                object[] args = { action, initiatorEmpireIndex, mine, theirs };
                MiFillDiplomaticBadgesFor.Invoke(diplomaticState, args);
                myDelta = args[2] as int[];
                otherDelta = args[3] as int[];
                return myDelta != null && myDelta.Length == BadgeCount &&
                       otherDelta != null && otherDelta.Length == BadgeCount;
            }
            catch
            {
                SocietyRead.Unavailable();
                myDelta = null;
                otherDelta = null;
                return false;
            }
        }

        private static List<DiplomaticBadgeDeltaDto> BuildBadgeDeltaList(int[] deltas, int[] currentBadges)
        {
            var list = new List<DiplomaticBadgeDeltaDto>();
            if (deltas == null) return list;
            int count = Math.Min(deltas.Length, BadgeCount);
            for (int b = 0; b < count; b++)
            {
                int delta = deltas[b];
                if (delta == 0) continue;
                var badge = (SimDiplomaticBadge)b;
                if (!Enum.IsDefined(typeof(SimDiplomaticBadge), badge)) continue;
                int? afterLevel = currentBadges != null && b < currentBadges.Length
                    ? (int?)(currentBadges[b] + delta)
                    : null;
                list.Add(new DiplomaticBadgeDeltaDto
                {
                    BadgeName = badge.ToString(),
                    Delta = delta,
                    AfterLevel = afterLevel
                });
            }
            return list;
        }

        private static readonly FieldInfo FiRelationCurrentState = SimRelationType == null ? null :
            AccessTools.Field(SimRelationType, "CurrentState");

        // DiplomaticScreen_ActionItem.Refresh dispatches proposals and counters to
        // ComputeTooltipInfo. Their state and levels describe the same offer IF signed.
        // Ordinary buttons (including signing) use DiplomaticRelationDetailInfo.Synchronize.
        internal static bool TryGetDestinationAgreements(
            object simRelation, SimDiplomaticAction action, TurnMetaAndVictoryState viewer,
            MajorDiplomaticRelationDto relation, out string destinationState, out string destinationAgreements)
        {
            destinationState = null;
            destinationAgreements = null;
            if (simRelation == null || viewer == null || relation == null) return false;

            // The UI lowers these levels inline. The native agreement helper has no
            // read-only downgrade operation. Report only the independent state reading.
            if (action is SimDiplomaticAction.BreakCulturalAgreement or SimDiplomaticAction.BreakEconomicalAgreement
                or SimDiplomaticAction.BreakInformationAgreement or SimDiplomaticAction.BreakMilitaryAgreement)
            {
                if (!DiplomacyL1Access.TryGetDestinationStateType(simRelation, action, out var nativeState) ||
                    nativeState == DiplomaticStateType.Unknown || nativeState == DiplomaticStateType.Count) return false;
                destinationState = nativeState.ToString();
                return true;
            }
            if (FiRelationDiplomaticState == null || FiRelationCurrentAgreements == null) return false;

            try
            {
                object diplomaticState = FiRelationDiplomaticState.GetValue(simRelation);
                if (diplomaticState == null) return false;

                TreatyType? treaty = null;
                AgreementCategory? upgrade = null;
                switch (action)
                {
                    case SimDiplomaticAction.ProposeAllianceTreaty: treaty = TreatyType.Alliance; break;
                    case SimDiplomaticAction.ProposeEndWarTreaty: treaty = TreatyType.EndWar; break;
                    case SimDiplomaticAction.ProposeEndCrisisTreaty: treaty = TreatyType.EndCrisis; break;
                    case SimDiplomaticAction.CounterTreaty:
                    case SimDiplomaticAction.SignTreaty:
                        if (FiStateCurrentTreatyInfo?.GetValue(diplomaticState) is not TreatyInfo ti ||
                            ti.TreatyType == TreatyType.None || !Enum.IsDefined(typeof(TreatyType), ti.TreatyType) ||
                            relation.PendingTreatyPropositions?.Count != 1) return false;
                        var tp = relation.PendingTreatyPropositions[0];
                        if (tp == null || tp.TreatyType != ti.TreatyType.ToString() ||
                            !MatchesOffer(viewer, relation, ti.PropositionInfo, tp.PropositionStatus,
                                tp.InitiatorEmpireIndex, tp.SignerEmpireIndex, tp.TurnProposed, tp.BribeExact)) return false;
                        treaty = ti.TreatyType;
                        break;
                    case SimDiplomaticAction.ProposeEconomicalAgreement: upgrade = AgreementCategory.Economical; break;
                    case SimDiplomaticAction.ProposeInformationAgreement: upgrade = AgreementCategory.Information; break;
                    case SimDiplomaticAction.ProposeCulturalAgreement: upgrade = AgreementCategory.Cultural; break;
                    case SimDiplomaticAction.ProposeMilitaryAgreement: upgrade = AgreementCategory.Military; break;
                    case SimDiplomaticAction.CounterAgreement:
                    case SimDiplomaticAction.SignAgreement:
                        var ap = relation.PendingAgreementProposition;
                        if (ap == null || FiStateCurrentAgreementsInfo?.GetValue(diplomaticState) is not UpgradeAgreementProposition ai ||
                            ai.Category == AgreementCategory.Count || !Enum.IsDefined(typeof(AgreementCategory), ai.Category) ||
                            ap.Category != ai.Category.ToString() ||
                            !MatchesOffer(viewer, relation, ai.PropositionInfo, ap.Status,
                                ap.InitiatorEmpireIndex, ap.SignerEmpireIndex, ap.TurnProposed, ap.BribeExact)) return false;
                        upgrade = ai.Category;
                        break;
                }

                DiplomaticStateType state;
                Agreements dest;
                bool signing = action == SimDiplomaticAction.SignTreaty || action == SimDiplomaticAction.SignAgreement;
                bool immediate = signing || (!treaty.HasValue && !upgrade.HasValue);
                if (treaty.HasValue)
                {
                    if (!TryFillTreatyUpdateInfo(diplomaticState, treaty.Value, out var update)) return false;
                    state = update.StateTypeUpdate;
                    dest = update.AgreementsUpdate;
                }
                else
                {
                    if (FiRelationCurrentState?.GetValue(simRelation) is not DiplomaticStateType current ||
                        FiRelationCurrentAgreements.GetValue(simRelation) is not Agreements levels) return false;
                    state = current;
                    dest = levels;
                    if (upgrade.HasValue &&
                        (FiStateLowestAgreements?.GetValue(diplomaticState) is not Agreements lowest ||
                         FiStateHighestAgreements?.GetValue(diplomaticState) is not Agreements highest ||
                         !TryFillUpgradedAgreements(upgrade.Value, levels, lowest, highest, out dest))) return false;
                }
                if (immediate && (!DiplomacyL1Access.TryGetDestinationStateType(simRelation, action, out state) ||
                    !TryClampToDestinationState(simRelation, state, ref dest))) return false;

                if (state == DiplomaticStateType.Unknown || state == DiplomaticStateType.Count ||
                    !Enum.IsDefined(typeof(DiplomaticStateType), state) || dest.Equals(Agreements.Unknown)) return false;
                string levelsText = dest.ToString();
                if (string.IsNullOrWhiteSpace(levelsText)) return false;
                destinationState = state.ToString();
                destinationAgreements = levelsText;
                return true;
            }
            catch
            {
                SocietyRead.Unavailable();
                return false;
            }
        }

        private static bool MatchesOffer(TurnMetaAndVictoryState viewer, MajorDiplomaticRelationDto relation,
            DiplomaticPropositionInfo live, string status, int initiator, int signer, int turn, decimal? price)
        {
            // No answer preview from a stale or unrelated offer. A counter may
            // have the same signer as its original initiator.
            return live.CanBeSignedBy(viewer.EmpireIndex) && signer == viewer.EmpireIndex &&
                DiplomaticViewerRules.IsBilateralProposal(viewer.EmpireIndex, relation.OtherEmpireIndex, initiator, signer) &&
                status == live.Status.ToString() && initiator == live.EmpireIndexWhoInitiated &&
                signer == live.EmpireIndexWhoNeedToSign && turn >= 0 && turn <= viewer.Turn &&
                turn == live.TurnWhenProposed && price == NativeValue.ExactPrice(live.Bribe);
        }

        private static bool TryFillTreatyUpdateInfo(object diplomaticState, TreatyType treatyType, out TreatyUpdateInfo updateInfo)
        {
            updateInfo = default(TreatyUpdateInfo);
            if (MiFillTreatyUpdateInfo == null) return false;
            object[] args = { treatyType, updateInfo };
            MiFillTreatyUpdateInfo.Invoke(diplomaticState, args);
            updateInfo = (TreatyUpdateInfo)args[1];
            return true;
        }

        private static bool TryFillUpgradedAgreements(
            AgreementCategory category,
            Agreements current,
            Agreements lowest,
            Agreements highest,
            out Agreements upgraded)
        {
            upgraded = current;
            if (MiFillUpgradedAgreements == null) return false;
            object[] args = { category, current, lowest, highest };
            MiFillUpgradedAgreements.Invoke(null, args);
            upgraded = (Agreements)args[1];
            return true;
        }

        private static bool TryClampToDestinationState(object simRelation, DiplomaticStateType destinationStateType, ref Agreements agreements)
        {
            if (FiRelationAllStates == null || MiFillAgreementsBound == null || MiClampAgreements == null)
                return false;
            var allStates = FiRelationAllStates.GetValue(simRelation) as Array;
            int idx = (int)destinationStateType;
            if (allStates == null || idx < 0 || idx >= allStates.Length) return false;
            object destState = allStates.GetValue(idx);
            if (destState == null) return false;

            object[] boundArgs = { Agreements.Unknown, Agreements.Unknown };
            MiFillAgreementsBound.Invoke(destState, boundArgs);
            var lowest = (Agreements)boundArgs[0];
            var highest = (Agreements)boundArgs[1];

            object[] clampArgs = { agreements, lowest, highest };
            MiClampAgreements.Invoke(null, clampArgs);
            agreements = (Agreements)clampArgs[0];
            return true;
        }

        /// <summary>
        /// Strictly FoW-safe partner city-territory counts for surrender/vassalization planning:
        /// counts ONLY viewer-explored territories (ExploredTerritories), viewer-captured or
        /// live-visible occupied partner city territories, and explored city territories of
        /// viewer-known partner vassals (gated on IsFullyKnown &amp;&amp; ReputationVisibility.FullContact).
        /// </summary>
        internal static void FillKnownPartnerTerritoryTerms(
            EmpireCompleteHumanView view,
            MajorDiplomaticRelationDto relDto,
            AIGameSnapshot gameSnap,
            UIGameData uiGameData)
        {
            if (view?.Meta == null || view.Map?.ExploredTerritories == null || relDto == null) return;
            int viewer = view.Meta.EmpireIndex;
            int peer = relDto.OtherEmpireIndex;
            if (viewer < 0 || peer < 0 || viewer == peer ||
                relDto.OtherIsAlive != true || !DiplomaticViewerRules.KnowsMajor(view.Meta, peer))
                return;

            var territories = view.Map.ExploredTerritories;
            int knownCityTerrCount = 0;
            for (int i = 0; i < territories.Count; i++)
            {
                var t = territories[i];
                if (t != null && t.Claimed == true && t.IsOwnedByCity == true && t.OwnerEmpireIndex == peer)
                    knownCityTerrCount++;
            }
            relDto.KnownPartnerCityTerritoryCount = knownCityTerrCount;

            if (relDto.IsFullyKnown == true &&
                relDto.Conflict?.KnownPartnerVassals != null &&
                ReputationVisibility.FullContact(relDto.Conflict.EffectiveState))
            {
                var knownVassals = new HashSet<int>();
                for (int i = 0; i < relDto.Conflict.KnownPartnerVassals.Count; i++)
                {
                    int vId = relDto.Conflict.KnownPartnerVassals[i];
                    if (vId >= 0 && vId != peer && DiplomaticViewerRules.KnowsMajor(view.Meta, vId))
                        knownVassals.Add(vId);
                }
                int knownVassalCityTerrCount = 0;
                if (knownVassals.Count > 0)
                {
                    for (int i = 0; i < territories.Count; i++)
                    {
                        var t = territories[i];
                        if (t != null && t.Claimed == true && t.IsOwnedByCity == true &&
                            t.OwnerEmpireIndex.HasValue && knownVassals.Contains(t.OwnerEmpireIndex.Value))
                            knownVassalCityTerrCount++;
                    }
                }
                relDto.KnownPartnerVassalCityTerritoryCount = knownVassalCityTerrCount;
            }

            // R7-B1: Read synchronous L1 Sandbox.World.TerritoryInfo & Sandbox.World.SettlementInfo
            // primary via WorldL1Pools (validated frame/pool allocation), falling back to PresentationData
            // only when L1 pools are unavailable.
            bool hasL1SettPool = WorldL1Pools.TryGetSettlementInfoPool(out var l1SettPool, out int l1SettCap);
            bool hasL1TerrPool = hasL1SettPool && WorldL1Pools.TryGetTerritoryInfo(0, out _, out _);
            bool hasUiPools = !hasL1TerrPool && uiGameData != null &&
                uiGameData.TerritoryInfo.Data != null && uiGameData.TerritoryInfo.Frame >= 0 &&
                uiGameData.SettlementInfo.Data != null && uiGameData.SettlementInfo.Frame >= 0;
            if (hasL1TerrPool || hasUiPools)
            {
                int uiTerrLen = hasUiPools ? Math.Min(uiGameData.TerritoryInfo.Length, uiGameData.TerritoryInfo.Data.Length) : 0;
                int settLen = hasL1TerrPool ? l1SettCap : Math.Min(uiGameData.SettlementInfo.Length, uiGameData.SettlementInfo.Data.Length);
                int occupiedCount = 0;
                var occupiedCities = new List<KnownOccupiedCityDto>();
                var occupiedByGuid = new Dictionary<ulong, KnownOccupiedCityDto>();
                for (int i = 0; i < territories.Count; i++)
                {
                    var t = territories[i];
                    if (t == null || t.TerritoryIndex < 0) continue;
                    TerritoryInfo ti;
                    if (hasL1TerrPool)
                    {
                        if (!WorldL1Pools.TryGetTerritoryInfo(t.TerritoryIndex, out ti, out _)) continue;
                    }
                    else
                    {
                        if (t.TerritoryIndex >= uiTerrLen) continue;
                        ti = uiGameData.TerritoryInfo[t.TerritoryIndex];
                        if (ti.TerritoryIndex != t.TerritoryIndex) continue;
                    }
                    if (!ti.Claimed || !ti.IsOwnedByCity || ti.SettlementIndex < 0 || ti.SettlementIndex >= settLen) continue;
                    var si = hasL1TerrPool ? l1SettPool[ti.SettlementIndex] : uiGameData.SettlementInfo[ti.SettlementIndex];
                    if (si.PoolAllocationIndex != ti.SettlementIndex ||
                        si.SimulationEntityGUID != ti.SettlementGUID ||
                        si.SettlementStatus != SettlementStatuses.City ||
                        !si.IsCaptured ||
                        si.OriginalEmpireIndex != peer)
                        continue;

                    bool occupationVisible = si.EmpireIndex == viewer ||
                        (gameSnap?.VisibilityMap != null &&
                         si.TileIndex >= 0 && si.TileIndex < gameSnap.VisibilityMap.Length &&
                         gameSnap.IsPositionVisibleFor(si.TileIndex, viewer) &&
                         DiplomaticViewerRules.KnowsMajor(view.Meta, si.EmpireIndex));
                    if (!occupationVisible)
                        continue;

                    occupiedCount++;

                    ulong settlementGuid = (ulong)si.SimulationEntityGUID;
                    SettlementCompleteState ownMatch = null;
                    if (si.EmpireIndex == viewer && view.Settlements != null && settlementGuid > 0UL)
                    {
                        for (int sIdx = 0; sIdx < view.Settlements.Count; sIdx++)
                        {
                            var cand = view.Settlements[sIdx];
                            if (cand != null && cand.SettlementGuid == settlementGuid)
                            {
                                ownMatch = cand;
                                break;
                            }
                        }
                    }

                    string cityName = string.Empty;
                    if (ownMatch != null && !string.IsNullOrWhiteSpace(ownMatch.Name))
                        cityName = ownMatch.Name.Trim();
                    else if (!string.IsNullOrWhiteSpace(t.SettlementName))
                        cityName = t.SettlementName.Trim();
                    else if (settlementGuid > 0UL)
                        cityName = TryResolveVisibleSettlementName(settlementGuid);

                    bool isMainTerritory =
                        (ownMatch != null && ownMatch.MainTerritoryIndex == t.TerritoryIndex) ||
                        (si.TileIndex >= 0 && ti.AdministrativeDistrictTileIndex == si.TileIndex);
                    int entryTerritory = ownMatch != null && ownMatch.MainTerritoryIndex >= 0
                        ? ownMatch.MainTerritoryIndex
                        : t.TerritoryIndex;

                    if (settlementGuid > 0UL && occupiedByGuid.TryGetValue(settlementGuid, out var existing))
                    {
                        if (isMainTerritory && t.TerritoryIndex >= 0)
                            existing.TerritoryIndex = t.TerritoryIndex;
                        if (string.IsNullOrEmpty(existing.Name) && !string.IsNullOrEmpty(cityName))
                            existing.Name = cityName;
                    }
                    else
                    {
                        var entry = new KnownOccupiedCityDto
                        {
                            Name = cityName,
                            TerritoryIndex = entryTerritory,
                            OccupierEmpireIndex = si.EmpireIndex >= 0 ? (int?)si.EmpireIndex : null,
                            SettlementGuid = settlementGuid > 0UL ? (ulong?)settlementGuid : null
                        };
                        if (settlementGuid > 0UL)
                            occupiedByGuid[settlementGuid] = entry;
                        occupiedCities.Add(entry);
                    }
                }

                occupiedCities.Sort((a, b) =>
                {
                    int cmp = a.TerritoryIndex.CompareTo(b.TerritoryIndex);
                    if (cmp != 0) return cmp;
                    cmp = Nullable.Compare(a.SettlementGuid, b.SettlementGuid);
                    if (cmp != 0) return cmp;
                    return string.CompareOrdinal(a.Name, b.Name);
                });
                relDto.KnownPartnerOccupiedCityTerritoryCount = occupiedCount;
                relDto.KnownPartnerOccupiedCities = occupiedCities;
            }
        }

        private static string TryResolveVisibleSettlementName(ulong settlementGuid)
        {
            if (settlementGuid == 0UL || FiSettlementEntityName == null || SettlementSimType == null)
                return string.Empty;
            try
            {
                object simSett = SandboxAccess.TryGetRawSimulationEntityObject(settlementGuid);
                if (simSett == null || !SettlementSimType.IsInstanceOfType(simSett))
                    return string.Empty;
                if (FiSettlementEntityName.GetValue(simSett) is EntityNameInfo nameInfo)
                {
                    string raw = nameInfo.GetValidUserDefinedNameOrNull();
                    if (string.IsNullOrWhiteSpace(raw)) raw = nameInfo.GetFullName();
                    if (string.IsNullOrWhiteSpace(raw)) raw = nameInfo.UniqueName;
                    if (string.IsNullOrWhiteSpace(raw) && !StaticString.IsNullOrEmpty(nameInfo.DefinitionName))
                        raw = LocalizationResolver.Localize(nameInfo.DefinitionName);
                    if (!string.IsNullOrWhiteSpace(raw))
                        return raw.Trim();
                }
            }
            catch { SocietyRead.Unavailable(); }
            return string.Empty;
        }
    }
}
