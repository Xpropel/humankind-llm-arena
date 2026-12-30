using System;
using System.Collections.Generic;
using Amplitude;
using Amplitude.Mercury.Data.Simulation;
using Amplitude.Mercury.Interop;
using Amplitude.Mercury.Interop.AI.Data;
using Amplitude.Mercury.Interop.AI.Entities;
using Amplitude.Mercury.Simulation;
using HumankindArena.Contracts;
using Math = System.Math;
using AIEmpire = Amplitude.Mercury.Interop.AI.Entities.MajorEmpire;
using AIDiplomaticEmbassy = Amplitude.Mercury.Interop.AI.Data.DiplomaticEmbassy;

namespace HumankindLLMBridge
{
    /// <summary>
    /// v0.6.5 (P1-2 / SRC-020/021/022/024, DTO-003/005/007): viewer-side diplomacy fact enrichment.
    ///
    /// Everything here reads the VIEWER's own <see cref="DiplomaticEmbassy"/> snapshot (the exporter passes
    /// <c>me.EmbassiesByEmpireIndex[other]</c>) plus the viewer's own demand/grievance arrays. The engine fills
    /// those AI-snapshot fields from L1 with exactly the values the human diplomacy screen computes
    /// (verified against DiplomaticEmbassy.Synchronize / DiplomaticConsulatHelper.ComputeLeverageActionInfos /
    /// DiplomaticAncillary.SimulationEventRaised_CreateDemand), so this is viewer-symmetric and FoW-safe:
    /// no foreign empire's private AI state is read and no E0-only UI snapshot is used.
    ///
    /// Fail-closed contract: list rows are only emitted when the engine array slot exists; -1 / empty mean
    /// "unknown" and are never replaced by invented values.
    /// </summary>
    internal static class DiplomacyRelationFacts
    {
        // IsFullyKnown reads only these two state fields. Populate a local value from
        // the selected seat's embassy, never the host player's diplomatic cursor.
        internal static bool? FullyKnown(AIDiplomaticEmbassy embassy)
        {
            if (embassy==null || !embassy.IsKnown ||
                !System.Enum.IsDefined(typeof(DiplomaticStateType),embassy.UsedState)) return null;
            var summary=new DiplomaticRelationSummaryInfo
            {
                CurrentState=embassy.CurrentState,
                VassalToExternalSubState=embassy.CurrentStateDetails.VassalToExternalSubState
            };
            return summary.IsFullyKnown();
        }

        // The summary brick presents the met partner's liege and vassals, never the partner's
        // private embassy list. Intersect each member with this seat's own contacts first.
        internal static EmbassyConflictDto Conflict(TurnMetaAndVictoryState meta,AIDiplomaticEmbassy emb,object own)
        {
            if (meta==null || emb==null || emb.Relation==null || !emb.IsKnown ||
                emb.OwnerEmpireIndex!=meta.EmpireIndex || emb.OtherEmpireIndex==meta.EmpireIndex ||
                !DiplomaticViewerRules.KnowsMajor(meta,emb.OtherEmpireIndex))return null;
            int me=meta.EmpireIndex, peer=emb.OtherEmpireIndex;
            var rel=emb.Relation;
            bool Pair(int i)=>i==me || i==peer;
            bool Known(int i)=>i!=peer && DiplomaticViewerRules.KnowsMajor(meta,i);
            int? When(int turn)=>turn>=0 && turn<=meta.Turn ? (int?)turn:null;
            DiplomaticPropositionDto Offer(string category,DiplomaticPropositionInfo p)
            {
                if (p.Status==TreatyStatus.None || !Pair(p.EmpireIndexWhoInitiated) ||
                    !Pair(p.EmpireIndexWhoNeedToSign) || !When(p.TurnWhenProposed).HasValue)return null;
                return new DiplomaticPropositionDto {
                    Category=category,Status=p.Status.ToString(),InitiatorEmpireIndex=p.EmpireIndexWhoInitiated,
                    SignerEmpireIndex=p.EmpireIndexWhoNeedToSign,TurnProposed=p.TurnWhenProposed,
                    // IL-verified (Amplitude.Mercury.Firstpass.dll): DiplomaticPropositionInfo::TurnWhenRefused
                    // is only ever written -1 (never populated with a refusal turn); TurnRefused remains null.
                    TurnRefused=(p.Status==TreatyStatus.Refused || p.Status==TreatyStatus.Insulted) &&
                        p.TurnWhenRefused>=p.TurnWhenProposed ? When(p.TurnWhenRefused):null,
                    Bribe=NativeValue.Price(p.Bribe),BribeExact=NativeValue.ExactPrice(p.Bribe)
                };
            }
            var crisis=rel.CrisisInfo;
            var data=new EmbassyConflictDto {
                ViewerEmpireIndex=me,PartnerEmpireIndex=peer,RelationState=rel.StateType.ToString(),
                EffectiveState=emb.UsedState.ToString(),
                ExternalSubState=emb.CurrentState==DiplomaticStateType.VassalToExternal
                    ? emb.CurrentStateDetails.VassalToExternalSubState.ToString():null,
                OwnerIsLiege=emb.CurrentState==DiplomaticStateType.VassalToLiege
                    ? (bool?)emb.CurrentStateDetails.OwnerIsLiege:null,
                CrisisStatus=crisis.CrisisStatus.ToString(),
                LastRefuserEmpireIndex=crisis.CrisisStatus==CrisisInfo.Status.DemandRefused &&
                    Pair(crisis.LastRefuserEmpireIndex)?(int?)crisis.LastRefuserEmpireIndex:null,
                InternationalCrisisWinnerEmpireIndex=crisis.CrisisStatus==CrisisInfo.Status.InternationalCrisisVoteEnded &&
                    Pair(crisis.InternationalCrisisWinnerEmpireIndex)?(int?)crisis.InternationalCrisisWinnerEmpireIndex:null,
                MustAnswerEnforcedDemand=emb.AnyEnforcedDemand,
                TurnWhenLastTreatyProposed=When(rel.TurnWhenLastTreatyProposed),
                Treaty=rel.Treaty.TreatyType!=TreatyType.None?Offer(rel.Treaty.TreatyType.ToString(),rel.Treaty.PropositionInfo):null,
                Agreement=Offer(rel.Agreement.PropositionCategory.ToString(),rel.Agreement.PropositionInfo)
            };
            var partner=emb.OtherEmpire;
            if (partner!=null && partner.EmpireIndex==peer && partner.IsAlive && FullyKnown(emb)==true && ReputationVisibility.FullContact(data.EffectiveState))
            {
                if (Known(partner.LiegeIndex))data.KnownPartnerLiege=partner.LiegeIndex;
                if (partner.Vassals!=null)
                {
                    data.KnownPartnerVassals=new List<int>();
                    foreach(int id in partner.Vassals)
                        if (Known(id) && !data.KnownPartnerVassals.Contains(id))data.KnownPartnerVassals.Add(id);
                }
                if (partner.EmbassiesByEmpireIndex!=null)
                {
                    data.KnownThirdPartyRelations=new List<ThirdPartyRelationDto>();
                    for (int z=0;z<partner.EmbassiesByEmpireIndex.Length;z++)
                    {
                        if (z==me || z==peer || !DiplomaticViewerRules.KnowsMajor(meta,z))continue;
                        var pe=partner.EmbassiesByEmpireIndex[z];
                        if (pe==null || !pe.IsKnown || pe.OwnerEmpireIndex!=peer || pe.OtherEmpireIndex!=z)continue;
                        var eff=pe.UsedState;
                        if (!Enum.IsDefined(typeof(DiplomaticStateType),eff) ||
                            eff==DiplomaticStateType.Unknown ||
                            eff==DiplomaticStateType.PartialyEliminated ||
                            eff==DiplomaticStateType.BothEliminated ||
                            pe.CurrentState==DiplomaticStateType.PartialyEliminated ||
                            pe.CurrentState==DiplomaticStateType.BothEliminated)continue;
                        data.KnownThirdPartyRelations.Add(new ThirdPartyRelationDto
                        {
                            ThirdPartyEmpireIndex=z,
                            DiplomaticState=pe.CurrentState.ToString(),
                            EffectiveState=eff.ToString()
                        });
                    }
                }
            }
            // Read the player's own stall flag, not a failure token supplied by an unrelated action.
            if (own!=null && FullyKnown(emb)==true)
            {
                try
                {
                    if (HarmonyLib.AccessTools.Field(own.GetType(),"HasStalled")?.GetValue(own) is bool stalled)
                        data.HasStalled=stalled;
                }
                catch (Exception) { SocietyRead.Unavailable(); }
            }
            return data;
        }

        // ------------------------------------------------------------------------------------------------
        // Leverage / bribe / grievance-opportunity surface + the two new scalar embassy facts.
        // ------------------------------------------------------------------------------------------------
        public static void FillViewerEmbassyFacts(
            MajorDiplomaticRelationDto dto,
            AIDiplomaticEmbassy emb,
            int currentTurn, bool? expansionActive)
        {
            if (dto == null || emb == null) return;

            if (dto.IsFullyKnown == true)
            {
                dto.ViewerAccess = new EmbassyAccessDto
                {
                    ViewerEmpireIndex = emb.OwnerEmpireIndex,
                    PartnerEmpireIndex = emb.OtherEmpireIndex,
                    CanCrossTerritory = emb.CanCrossTerritory,
                    CanCrossCity = emb.CanCrossCity,
                    CanCrossBattle = emb.CanCrossBattle,
                    CanJoinBattle = emb.CanJoinBattle,
                    BaseWarSupport = emb.BaseMorale,
                    ProposalTimeoutEndTurn = emb.TurnAtWhichPropositionTimeoutEnds,
                    AllOutWarStabilityPenalty = float.IsNaN(emb.AllOutWarStabilityPenalty) ||
                        float.IsInfinity(emb.AllOutWarStabilityPenalty) ? (float?)null : emb.AllOutWarStabilityPenalty,
                    OwnedTradeRoadsCount = emb.OwnedTradeRoadsCount >= 0 ? (int?)emb.OwnedTradeRoadsCount : null,
                    CurrentAbilities = NativeFlags.Describe(emb.CurrentAbilities)
                };
                FillBribeCosts(dto, emb);

                // Same per-snapshot pack flag as the diplomatic cursor's leverage display.
                // Unknown activation cannot turn an unused stock slot into a measured zero.
                if (expansionActive == true)
                {
                    dto.MyLeverageStockExact = NativeValue.ExactPrice(emb.LeverageActionPointStock);
                    dto.MyLeverageStock = NativeValue.Price(emb.LeverageActionPointStock);
                    FillLeverageActions(dto, emb, currentTurn);
                    float reduction=emb.InstantMoraleGainByLeverageActionReduceWar;
                    dto.InstantMoraleGainByLeverageActionReduceWar = float.IsNaN(reduction) || float.IsInfinity(reduction)
                        ? (float?)null : reduction;
                    dto.RenounceGrievanceLeveragePoint = NativeValue.Price(emb.RenounceGrievanceLeveragePoint);
                    dto.RenounceGrievanceLeveragePointExact = NativeValue.ExactPrice(emb.RenounceGrievanceLeveragePoint);
                }
                FillGrievanceOpportunities(dto, emb);
            }
        }

        private static void FillLeverageActions(MajorDiplomaticRelationDto dto, AIDiplomaticEmbassy emb, int currentTurn)
        {
            var actions = emb.LeverageActions;
            if (actions == null || actions.Length == 0) return;
            var lastUsed = emb.LastLeveragActionTurnPerAction;
            for (int i = 0; i < actions.Length; i++)
            {
                var info = actions[i];
                // The native consulate hides this item even if other failure flags are also set.
                if ((info.ConsulatActionFailureFlags & ConsulatActionFailureFlags.FeatureNotImplemented) != 0) continue;
                var row = new LeverageActionDto
                {
                    Name = info.DiplomaticAction.ToString(),
                    IsAvailable = info.ConsulatActionFailureFlags == ConsulatActionFailureFlags.None,
                    FailureFlags = info.ConsulatActionFailureFlags.ToString(),
                    LeveragePointCost = NativeValue.Price(info.LeveragePointCost),
                    LeveragePointCostExact = NativeValue.ExactPrice(info.LeveragePointCost),
                    Value = NativeValue.Number(info.Value),
                    ValueExact = NativeValue.Exact(info.Value),
                    AppliedStatusName = StaticString.IsNullOrEmpty(info.AppliedStatusName)
                        ? string.Empty
                        : info.AppliedStatusName.ToString(),
                    DurationTurns = SocietyRead.Count(info.Duration)
                };
                int index=(int)info.DiplomaticAction;
                if (index!=i || index<0 || index>=(int)DiplomaticConsulatAction.Count)continue;
                if (lastUsed!=null && index<lastUsed.Length && lastUsed[index]>0 && lastUsed[index]<=currentTurn)
                    row.LastUsedTurn=lastUsed[index];
                dto.LeverageActions.Add(row);
            }
        }

        private static void FillBribeCosts(MajorDiplomaticRelationDto dto, AIDiplomaticEmbassy emb)
        {
            var agreementCosts = emb.BribeCostPerAgreementCategory;
            if (agreementCosts != null)
            {
                for (int i = 0; i < agreementCosts.Length; i++)
                {
                    var cost = NativeValue.ExactPrice(agreementCosts[i]);
                    if (!cost.HasValue) continue;
                    dto.BribeCosts.Add(new BribeCostDto
                    {
                        CostKind = "AgreementCategory",
                        Name = i < (int)AgreementCategory.Count ? ((AgreementCategory)i).ToString() : i.ToString(),
                        Index = i,
                        Cost = (float)cost.Value, CostExact = cost
                    });
                }
            }

            var treatyCosts = emb.BribeCostPerTreatyType;
            if (treatyCosts != null)
            {
                for (int i = 0; i < treatyCosts.Length; i++)
                {
                    var cost = NativeValue.ExactPrice(treatyCosts[i]);
                    if (!cost.HasValue) continue;
                    var treatyType = (TreatyType)i;
                    if (treatyType == TreatyType.None) continue;
                    string treatyName = Enum.IsDefined(typeof(TreatyType), treatyType) ? treatyType.ToString() : i.ToString();
                    if (string.Equals(treatyName, "Count", StringComparison.Ordinal)) continue;
                    dto.BribeCosts.Add(new BribeCostDto
                    {
                        CostKind = "TreatyType",
                        Name = treatyName,
                        Index = i,
                        Cost = (float)cost.Value, CostExact = cost
                    });
                }
            }
        }

        private static void FillGrievanceOpportunities(MajorDiplomaticRelationDto dto, AIDiplomaticEmbassy emb)
        {
            var available = emb.AvailableGrievances;
            int availableCount = available.Count;
            if (availableCount <= 0) return;

            // Grievance metadata (type/category/remaining lifetime) comes from the VIEWER's own grievance pool;
            // AvailableGrievances[] carries the pool indexes and AvailableDiplomaticGrievanceActions[] is
            // indexed by the SAME ORIGINAL grievance slot (NOT by a compacted list of the valid indexes).
            // B-M4: never compress the slots, otherwise every action's flags after the first -1 land on the
            // wrong grievance (silent FoW/semantics corruption). Skip the empty slot, keep the slot index.
            var perAction = emb.AvailableDiplomaticGrievanceActions;
            if (perAction == null || perAction.Length == 0) return;
            int actionCount = Math.Min(perAction.Length, (int)DiplomaticGrievanceAction.Count);
            for (int actionIdx = 0; actionIdx < actionCount; actionIdx++)
            {
                var flagsPerGrievance = perAction[actionIdx];
                if (flagsPerGrievance == null) continue;
                for (int slot = 0; slot < availableCount && slot < flagsPerGrievance.Length; slot++)
                {
                    int grievanceIndex = available[slot];
                    if (grievanceIndex < 0) continue;
                    var flags = flagsPerGrievance[slot];
                    var row = new GrievanceOpportunityDto
                    {
                        GrievanceIndex = grievanceIndex,
                        Action = ((DiplomaticGrievanceAction)actionIdx).ToString(),
                        IsAvailable = flags == DiplomaticGrievanceActionFailureFlags.None,
                        FailureFlags = flags.ToString()
                    };
                    dto.GrievanceOpportunities.Add(row);
                }
            }
        }

        /// <summary>Validate every original slot against the viewer pool before computing any previews.</summary>
        public static void FillViewerEmbassyGrievanceMetadata(MajorDiplomaticRelationDto dto, AIEmpire me,
            TurnMetaAndVictoryState meta, object simRelation, object viewerAmbassy, bool? expansionActive)
        {
            if (dto == null || dto.GrievanceOpportunities.Count == 0) return;
            var rows = dto.GrievanceOpportunities;
            int other = dto.OtherEmpireIndex;
            if (me == null || meta == null || meta.EmpireIndex != me.EmpireIndex || me.EmpireIndex == other ||
                dto.OtherIsAlive!=true || dto.IsFullyKnown!=true || !DiplomaticViewerRules.KnowsMajor(meta, other) || me.DiplomaticGrievances.Data == null)
            {
                rows.Clear();
                return;
            }
            var grievances = me.DiplomaticGrievances;
            for (int i = rows.Count - 1; i >= 0; i--)
            {
                var row = rows[i];
                int idx = row.GrievanceIndex;
                if (idx < 0 || idx >= grievances.Length || idx >= grievances.Data.Length)
                {
                    rows.RemoveAt(i);
                    continue;
                }
                var g = grievances[idx];
                if (!g.IsAllocated || g.MyEmpireIndex != me.EmpireIndex || g.OtherEmpireIndex != other ||
                    g.TurnWhenObserved > meta.Turn || g.Renounced || g.OverridedByDemand)
                {
                    rows.RemoveAt(i);
                    continue;
                }
                row.GrievanceType = g.GrievanceType.ToString();
                row.Category = g.Category.ToString();
                row.TurnObserved = g.TurnWhenObserved;
                row.MaxDuration = g.MaxDuration;
            }

            bool expansionDisabled = expansionActive != true;
            // The gains and usable count apply to an action on this embassy. Evaluate once per action.
            for (int actionIdx = 0; actionIdx < (int)DiplomaticGrievanceAction.Count; actionIdx++)
            {
                var action = (DiplomaticGrievanceAction)actionIdx;
                string name = action.ToString();
                var matches = rows.FindAll(r => r.Action == name);
                if (matches.Count == 0) continue;
                bool preview = DiplomacyL1Access.TryGetGrievanceMoral(viewerAmbassy, action, out FixedPoint mine, out FixedPoint theirs);
                int? count = DiplomacyL1Access.CountViewerGrievances(simRelation, me.EmpireIndex, action);
                if (count>0 && DiplomacyL1Access.TryBatchSlots(simRelation,viewerAmbassy,me.EmpireIndex,other,action,out var ids) &&
                    ids.Count==count)
                {
                    var usable=matches.FindAll(row=>row.IsAvailable);
                    if (usable.Count==ids.Count && usable.ConvertAll(row=>row.GrievanceIndex).TrueForAll(id=>id>=0))
                    {
                        bool same=true;
                        for (int slot=0;slot<ids.Count;slot++)
                            if(usable[slot].GrievanceIndex!=ids[slot]){same=false;break;}
                        if(same)foreach(var row in usable)row.BatchAvailable=true;
                    }
                }
                decimal? gain = expansionDisabled || dto.IsFullyKnown != true ? (decimal?)null : DiplomacyL1Access.GrievanceLeverageGain(me.EmpireIndex, other, action);
                if (!gain.HasValue && !expansionDisabled && dto.IsFullyKnown == true && action == DiplomaticGrievanceAction.RenounceGrievance)
                    gain = dto.RenounceGrievanceLeveragePointExact;
                foreach (var row in matches)
                {
                    // Grievance action info has no debit field. Leverage earned is not an action cost.
                    row.LeveragePointGain = (float?)gain;
                    row.LeveragePointGainExact=gain;
                    if (count >= 0 && count <= matches.Count) row.NumberOfUsableGrievances = count;
                    if (!preview) continue;
                    row.MoralGain = NativeValue.Number(mine);
                    row.OtherMoralGain = NativeValue.Number(theirs);
                    row.MoralGainExact=NativeValue.Exact(mine);
                    row.OtherMoralGainExact=NativeValue.Exact(theirs);
                    row.HasMoralPreview = true;
                }
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Gift metadata (DTO-007).
        // ------------------------------------------------------------------------------------------------

        /// <summary>
        /// Builds one GiftEntityOptionDto with the engine name/type/failure flags (same lookup the human gift panel
        /// does). Unresolvable entities keep their GUID only and produce a diagnostic warning instead of fake data.
        /// </summary>
        public static GiftEntityOptionDto BuildGiftEntityOption(
            ulong entityGuid,
            int initiatorEmpireIndex,
            int otherEmpireIndex,
            List<string> warnings)
        {
            var option = new GiftEntityOptionDto
            {
                EntityGuid = entityGuid,
                IsIncluded = true
            };
            string name;
            string giftType;
            string failureFlags;
            if (DiplomacyL1Access.TryGetGiftEntityInfo(
                    entityGuid, initiatorEmpireIndex, otherEmpireIndex, out name, out giftType, out failureFlags))
            {
                option.EntityName = name;
                option.GiftType = giftType;
                option.FailureFlags = failureFlags;
            }
            else if (warnings != null)
            {
                warnings.Add(
                    $"Diplomacy.GiftEntityUnresolved: guid={entityGuid} initiator=E{initiatorEmpireIndex} " +
                    "other=E" + otherEmpireIndex + " (entity not readable this frame; GUID kept, metadata left unknown)");
            }
            return option;
        }
    }
}
